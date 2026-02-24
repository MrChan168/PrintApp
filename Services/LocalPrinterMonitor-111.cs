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
    public class LocalPrinterMonitorbak
    {
        private bool _isRunning = false;
        private CancellationTokenSource _cts;
        private Dictionary<string, string> _lastStates = new Dictionary<string, string>();

        // public event Action<string, string, string> OnStatusChanged;
        // 修改为与原来定义一致的委托或Action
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
                     Logger.Error("监控线程异常: " + ex.Message);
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
                    // 先做网络检测 (最高优先级)
                    // ==========================================
                    bool isNetworkOnline = true;
                    // 只有能提取出 IP 的才需要 Ping，USB/LPT 打印机默认认为网络是通的
                    if (!string.IsNullOrEmpty(ipAddress))
                    {
                        isNetworkOnline = await CheckPrinterConnectivityAsync(ipAddress);
                    }

                    // 将网络状态传给分析逻辑，防止误判
                    (string status, string fault) = AnalyzeFinalStatus(info.Status, info.ErrorState, info.WorkOffline, isNetworkOnline);

                    // C. 变更通知
                    string currentFingerprint = $"{status}|{fault}";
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
                 Logger.Error($"状态检查失败: {ex.Message}");    
            }
        }

        /// <summary>
        /// 核心状态分析逻辑
        /// </summary>
        private (string Status, string Fault) AnalyzeFinalStatus(int wmiStatus, int errorState, bool isWorkOffline, bool isNetworkOnline)
        {
            // 1. 物理掉线 (最高优先级)
            // 如果 Ping 不通，WMI 说什么都是废话，肯定是关机或断网
            if (!isNetworkOnline)
            {
                return ("故障", "网络不通/设备关机");
            }

            // 2. 软件脱机 (用户在 Windows 里点了"脱机使用打印机")
            if (isWorkOffline)
            {
                return ("暂停", "系统已设置脱机");
            }

            // 3. 分析 WMI 状态码 (此时已知设备是开机且联网的)
            switch (wmiStatus)
            {
                case 3: // Idle (空闲)
                    return ("就绪", "正常");

                case 4: // Printing
                    return ("打印中", "正在工作");

                case 5: // Warmup
                    return ("预热中", "正在预热");

                // [关键修复] 处理墨粉不足/未知错误
                // 如果是 1(Other) 或 2(Unknown)，但网络是通的，说明是硬件警告，不是离线
                case 1:
                case 2:
                    return ("警告", ParseErrorState(errorState)); // 解析具体的错误码

                case 7: // Offline (驱动层面的离线)
                    // 有些驱动在严重缺墨时也会报 7，但既然 Ping 通，我们报检查设备
                    return ("故障", "驱动报告离线(请检查耗材/盖板)");

                default:
                    // 其他状态，既然网络通，就视为警告
                    return ("警告", $"设备状态码:{wmiStatus}");
            }
        }

        /// <summary>
        /// 解析 DetectedErrorState (基于 Win32_Printer 标准枚举值)
        /// </summary>
        private string ParseErrorState(int errorState)
        {
            // Win32_Printer DetectedErrorState 标准枚举值
            switch (errorState)
            {
                case 0: return "设备状态未知(需人工检查)";
                case 1: return "其他错误";
                case 2: return "正常";
                case 3: return "缺纸";      // Low Paper
                case 4: return "无纸";          // No Paper
                case 5: return "墨粉/墨水不足"; // Low Toner
                case 6: return "无墨粉/墨水";   // No Toner
                case 7: return "打印机盖打开";     // Door Open
                case 8: return "卡纸";          // Jammed
                case 9: return "设备离线";      // Offline
                case 10: return "需要维护/报修";       // Service Requested
                case 11: return "出纸盒已满";     // Output Bin Full
                default: return $"硬件异常(代码:{errorState})";
            }
        }

        /// <summary>
        /// 检测 TCP 9100 端口连通性
        /// </summary>
        private async Task<bool> CheckPrinterConnectivityAsync(string ipAddress)
        {
            // 如果 IP 为空，无法检测，默认返回 true (交给 WMI 判断)
            if (string.IsNullOrEmpty(ipAddress)) return true;

            try
            {
                using (var client = new TcpClient())
                {
                    // 设置 1.5秒 超时，避免 WMI 轮询被长久阻塞
                    var connectTask = client.ConnectAsync(ipAddress, 9100);
                    var timeoutTask = Task.Delay(1500);

                    var completedTask = await Task.WhenAny(connectTask, timeoutTask);

                    if (completedTask == timeoutTask) return false; // 超时
                    return client.Connected;
                }
            }
            catch
            {
                return false;
            }
        }

        private string ExtractIpAddress(string portName)
        {
            if (string.IsNullOrEmpty(portName)) return null;

            // 1. 标准 TCP/IP 端口 (如 "IP_192.168.1.100")
            if (portName.StartsWith("IP_"))
                return portName.Substring(3);

            // 2. 纯 IP 地址 (简单判断：包含3个点)
            if (portName.Count(c => c == '.') == 3 && !portName.Any(char.IsLetter))
                return portName;

            // 3. WSD 端口 / USB / LPT
            return null;
        }
    }
}
