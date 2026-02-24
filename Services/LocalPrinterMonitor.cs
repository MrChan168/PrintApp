using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Net.Sockets;
using PrintApp.Utils;

namespace PrintApp.Services
{
    /// <summary>
    /// 本地打印机状态监控服务
    /// </summary>
    public class LocalPrinterMonitor
    {
        // [新增] 静态集合，存储被忽略的错误码 (由 PrinterWarningConfigForm 修改，或启动时从 Config 读取)
        // 例如：包含 5 表示忽略"墨粉不足"
        public static HashSet<int> IgnoredErrorCodes = new HashSet<int>();

        private bool _isRunning = false;
        private CancellationTokenSource _cts;
        private Dictionary<string, string> _lastStates = new Dictionary<string, string>();

        // 委托定义
        public delegate void StatusChangedHandler(string printerName, string status, string faultDescription);
        public event StatusChangedHandler OnStatusChanged;

        private List<string> _monitoredDriverNames = new List<string>();
        private readonly object _lockObj = new object();

        public void UpdateMonitoredDevices(IEnumerable<string> driverNames)
        {
            lock (_lockObj)
            {
                _monitoredDriverNames = driverNames.Distinct().ToList();
            }
        }

        public void Start()
        {
            if (_isRunning) return;
            _isRunning = true;
            _cts = new CancellationTokenSource();
            Task.Factory.StartNew(() => MonitorLoop(_cts.Token), TaskCreationOptions.LongRunning);
        }

        public void Stop()
        {
            _isRunning = false;
            _cts?.Cancel();
        }

        private async void MonitorLoop(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    List<string> targets;
                    lock (_lockObj) targets = new List<string>(_monitoredDriverNames);

                    if (targets.Count > 0)
                    {
                        await CheckPrintersStatusAsync(targets);
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine("监控线程异常: " + ex.Message);
                    // Logger.Error("监控线程异常: " + ex.Message);
                }

                await Task.Delay(5000, token); // 5秒轮询
            }
        }

        private async Task CheckPrintersStatusAsync(List<string> targets)
        {
            try
            {
                // 1. 获取 WMI 数据
                string query = "SELECT Name, PrinterStatus, DetectedErrorState, WorkOffline, PortName FROM Win32_Printer";
                var printerInfos = new List<(string Name, int Status, int ErrorState, bool WorkOffline, string PortName)>();

                using (ManagementObjectSearcher searcher = new ManagementObjectSearcher(query))
                using (ManagementObjectCollection collection = searcher.Get())
                {
                    foreach (ManagementObject printer in collection)
                    {
                        string name = printer["Name"]?.ToString();
                        if (string.IsNullOrEmpty(name) || !targets.Contains(name)) continue;

                        bool isWorkOffline = printer["WorkOffline"] != null && Convert.ToBoolean(printer["WorkOffline"]);
                        int printerStatus = printer["PrinterStatus"] != null ? Convert.ToInt32(printer["PrinterStatus"]) : 0;
                        int errorState = printer["DetectedErrorState"] != null ? Convert.ToInt32(printer["DetectedErrorState"]) : 0;
                        string portName = printer["PortName"]?.ToString();

                        printerInfos.Add((name, printerStatus, errorState, isWorkOffline, portName));
                    }
                }

                // 2. 逐个分析状态
                foreach (var info in printerInfos)
                {
                    string driverName = info.Name;
                    string ipAddress = ExtractIpAddress(info.PortName);

                    // ==========================================
                    // A. 先做网络检测 (最高优先级)
                    // ==========================================
                    bool isNetworkOnline = true;
                    if (!string.IsNullOrEmpty(ipAddress))
                    {
                        isNetworkOnline = await CheckPrinterConnectivityAsync(ipAddress);
                    }

                    // ==========================================
                    // B. 综合判断最终状态 (传入 IgnoredErrorCodes 进行过滤)
                    // ==========================================
                    (string status, string fault) = AnalyzeFinalStatus(info.Status, info.ErrorState, info.WorkOffline, isNetworkOnline);

                    // C. 变更通知
                    string currentFingerprint = $"{status}|{fault}";

                    // 检查状态是否发生变化
                    bool isChanged = !_lastStates.ContainsKey(driverName) || _lastStates[driverName] != currentFingerprint;

                    if (isChanged)
                    {
                        _lastStates[driverName] = currentFingerprint;
                        OnStatusChanged?.Invoke(driverName, status, fault);
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"状态检查失败: {ex.Message}");
            }
        }

        /// <summary>
        /// 状态分析逻辑，支持忽略特定错误
        /// </summary>
        private (string Status, string Fault) AnalyzeFinalStatus(int wmiStatus, int errorState, bool isWorkOffline, bool isNetworkOnline)
        {
            // 1. 物理掉线 (最高优先级)
            if (!isNetworkOnline)
            {
                return ("故障", "网络不通/设备关机");
            }

            // 2. 软件脱机
            if (isWorkOffline)
            {
                return ("暂停", "系统已设置脱机");
            }

            // =========================================================
            // 检查是否在忽略列表中
            // 如果当前的 errorState 在用户勾选的忽略名单里，直接强制返回就绪
            // =========================================================
            if (IgnoredErrorCodes.Contains(errorState))
            {
                // 这里可以记录一条 Debug 日志，但在 UI 上欺骗用户说是正常的
                Logger.Info($"[已忽略警告] 代码: {errorState}");
                return ("就绪", "正常");

            }

            // 3. 分析 WMI 状态码
            switch (wmiStatus)
            {
                case 3: // Idle (空闲)
                    return ("就绪", "正常");

                case 4: // Printing
                    return ("打印中", "正在工作");

                case 5: // Warmup
                    return ("预热中", "正在预热");

                // 处理 WMI 的模糊状态 (1=Other, 2=Unknown)
                case 1:
                case 2:
                    return ("警告", ParseErrorState(errorState));

                case 7: // Offline (驱动报告离线)
                    return ("故障", "驱动报告离线(请检查耗材/盖板)");

                default:
                    return ("警告", $"设备状态码:{wmiStatus}");
            }
        }

        /// <summary>
        /// 解析错误码中文含义
        /// </summary>
        private string ParseErrorState(int errorState)
        {
            switch (errorState)
            {
                case 0: return "设备状态未知";
                case 1: return "其他错误";
                case 2: return "无错误";
                case 3: return "纸张不足";
                case 4: return "缺纸";
                case 5: return "墨粉/墨水不足";
                case 6: return "无墨粉/墨水";
                case 7: return "门/盖打开";
                case 8: return "卡纸";
                case 9: return "设备离线";
                case 10: return "需服务";
                case 11: return "出纸盘满";
                default: return $"硬件异常(代码:{errorState})";
            }
        }

        // --- 网络检测相关辅助方法 (保持不变) ---

        private async Task<bool> CheckPrinterConnectivityAsync(string ipAddress)
        {
            if (string.IsNullOrEmpty(ipAddress)) return true;
            try
            {
                using (var client = new TcpClient())
                {
                    var connectTask = client.ConnectAsync(ipAddress, 9100);
                    var timeoutTask = Task.Delay(1500); // 1.5秒超时
                    var completedTask = await Task.WhenAny(connectTask, timeoutTask);
                    return completedTask != timeoutTask && client.Connected;
                }
            }
            catch { return false; }
        }

        private string ExtractIpAddress(string portName)
        {
            if (string.IsNullOrEmpty(portName)) return null;
            if (portName.StartsWith("IP_")) return portName.Substring(3);
            if (portName.Count(c => c == '.') == 3 && !portName.Any(char.IsLetter)) return portName;
            return null;
        }
    }
}
