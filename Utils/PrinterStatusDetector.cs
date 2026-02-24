using PrintApp.Model;
using PrintApp.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Sockets;
using System.Printing;
using System.Text;
using System.Threading.Tasks;

namespace PrintApp.Utils
{
    /// <summary>
    /// 打印机检测
    /// </summary>
    public static class PrinterStatusDetector
    {
        public static async Task<PrinterCheckResult> CheckAsync(string printerName)
        {
            return await Task.Run(() =>
            {
                try
                {
                    var server = new LocalPrintServer();
                    var queue = server.GetPrintQueue(printerName);

                    queue.Refresh();
                    var status = queue.QueueStatus;

                    // 1️⃣ 硬错误（直接不可用）
                    if (Has(status, PrintQueueStatus.NotAvailable))
                        return Fail("打印机不可用", status);

                    if (Has(status, PrintQueueStatus.Offline))
                        return Fail("打印机脱机", status);

                    if (Has(status, PrintQueueStatus.Error))
                        return Fail("打印机错误", status);

                    if (Has(status, PrintQueueStatus.PaperOut))
                        return Fail("打印机缺纸", status);

                    if (Has(status, PrintQueueStatus.PaperJam))
                        return Fail("打印机卡纸", status);

                    //if (Has(status, PrintQueueStatus.TonerLow))
                    //    return Fail("打印机缺墨", status);

                    // 2️⃣ 有任务但全部异常
                    if (queue.NumberOfJobs > 0)
                    {
                        var jobs = queue.GetPrintJobInfoCollection();

                        bool allBlocked = jobs.All(j =>
                            j.JobStatus.HasFlag(PrintJobStatus.Blocked) ||
                            j.JobStatus.HasFlag(PrintJobStatus.Error) ||
                            j.JobStatus.HasFlag(PrintJobStatus.Offline));

                        if (allBlocked)
                            return Fail("打印任务阻塞", status);
                    }

                    // 3️⃣ 可用
                    return Success(status);
                }
                catch (Exception ex)
                {
                    return new PrinterCheckResult
                    {
                        IsAvailable = false,
                        Reason = "无法获取打印机状态：" + ex.Message
                    };
                }
            });
        }

        private static bool Has(PrintQueueStatus all, PrintQueueStatus flag)
            => (all & flag) == flag;

        private static PrinterCheckResult Fail(string reason, PrintQueueStatus status)
            => new PrinterCheckResult
            {
                IsAvailable = false,
                Reason = reason,
                Status = status
            };

        private static PrinterCheckResult Success(PrintQueueStatus status)
            => new PrinterCheckResult
            {
                IsAvailable = true,
                Status = status
            };
    }



    public static class PrinterDispatchJudge
    {
        public static async Task<PrinterDispatchCheckResult> CheckAsync(PrinterDevice device)
        {
            PrintQueue queue;

            // 1️⃣ 获取 PrintQueue（系统级）
            try
            {
                var server = new LocalPrintServer();
                queue = server.GetPrintQueue(device.SystemDriverName);
                queue.Refresh();
            }
            catch (Exception ex)
            {
                return PrinterDispatchCheckResult.Fail("无法获取打印队列");
            }

            // 2️⃣ 明确的队列故障（直接拦截）
            if (queue.IsOffline)
                return PrinterDispatchCheckResult.Fail("打印机脱机", queue.QueueStatus);

            var qs = queue.QueueStatus;
            if (qs.HasFlag(PrintQueueStatus.Offline) ||
                qs.HasFlag(PrintQueueStatus.Error) ||
                qs.HasFlag(PrintQueueStatus.NotAvailable) ||
                qs.HasFlag(PrintQueueStatus.UserIntervention))
            {
                return PrinterDispatchCheckResult.Fail("打印机队列异常", qs);
            }

            // 3️⃣ 端口 / 网络检测（关键）
            string ip = ExtractIpAddress(queue.QueuePort.Name);
            if (!string.IsNullOrEmpty(ip))
            {
                bool reachable = await CheckPrinterConnectivityAsync(ip);
                if (!reachable)
                {
                    return PrinterDispatchCheckResult.Fail("打印机网络不可达");
                }
            }

            return PrinterDispatchCheckResult.Ok();
        }

        private static string ExtractIpAddress(string portName)
        {
            if (string.IsNullOrEmpty(portName)) return null;

            // 1. 标准 TCP/IP 端口 (如 "IP_192.168.1.100")
            if (portName.StartsWith("IP_"))
                return portName.Substring(3);

            // 2. 纯 IP 地址 (简单判断：包含3个点)
            if (portName.Count(c => c == '.') == 3 && !portName.Any(char.IsLetter))
                return portName;

            // 3. WSD 端口 (如 "WSD-a011f19d...")
            // WSD 端口本质是 URL，无法直接 Ping，需依赖 Windows 自身的发现机制
            if (portName.StartsWith("WSD-"))
                return null; // 返回空，跳过 TCP 检测，回退到信任 WMI

            // 4. 本地端口 (USB001, LPT1 等)
            // 无法进行网络检测
            return null;
        }


        private static async Task<bool> CheckPrinterConnectivityAsync(string portName)
        {
            if (string.IsNullOrEmpty(portName)) return true;

            string ipAddress = ExtractIpAddress(portName);

            if (string.IsNullOrEmpty(ipAddress)) return true;

            try
            {
                using (var client = new TcpClient())
                {
                    // 设置 1.5秒 超时，避免 WMI 轮询被长久阻塞
                    var connectTask = client.ConnectAsync(ipAddress, 9100);
                    var timeoutTask = Task.Delay(1500);

                    var completedTask = await Task.WhenAny(connectTask, timeoutTask);

                    if (completedTask == timeoutTask) return false;
                    return client.Connected;
                }
            }
            catch
            {
                return false;
            }
        }

    }

}
