using PrintApp.Utils;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PrintApp.Services
{
    /// <summary>
    /// 物理打印服务
    /// 功能：调用操作系统或外部工具，将文件发送到指定打印机
    /// 策略：优先使用集成工具 (SumatraPDF) 静默打印，降级使用系统 Shell (printto) 打印
    /// </summary>
    public class PrintService
    {
        // 工具路径：程序运行目录/Tools/SumatraPDF.exe
        // 这是一个轻量级的 PDF 阅读器，支持强大的命令行打印功能
        private readonly string _toolPath;

        public PrintService()
        {
            // 确保您把 SumatraPDF.exe 放在了 bin/Debug/Tools 目录下
            // 或者在项目根目录新建 Tools 文件夹放入 exe，并设置"始终复制"
            _toolPath = Path.Combine(Application.StartupPath, "Tools", "SumatraPDF.exe");
        }

        /// <summary>
        /// 异步发送文件到打印机
        /// </summary>
        /// <param name="filePath">文件本地绝对路径 (必须存在)</param>
        /// <param name="printerName">目标打印机名称 (系统驱动名)</param>
        /// <returns>是否发送指令成功</returns>
        public async Task<bool> PrintFileAsync(string filePath, string printerName, bool isDuplex, int? copies)
        {
            return await Task.Run(() =>
            {
                Logger.Info($"待打印的文件物理路径:{filePath}");
                // 1. 基础检查
                if (!File.Exists(filePath))
                {
                    System.Diagnostics.Debug.WriteLine($"[打印失败] 文件不存在: {filePath}");
                    Logger.Error($"[打印失败] 文件不存在: {filePath}");
                    return false;
                }

                if (copies < 1) copies = 1;

                // 2. 策略选择
                string ext = Path.GetExtension(filePath).ToLower();

                // [特殊处理] Word 文档 (.doc, .docx) 不被 SumatraPDF 支持
                // 必须强制使用系统 Shell 打印 (依赖已安装的 Office 或 WPS)
                bool isWordDoc = (ext == ".doc" || ext == ".docx");
                // [核心方案] 优先使用 SumatraPDF (更稳定、支持静默、不依赖系统默认关联)
                if (File.Exists(_toolPath) && !isWordDoc)
                {
                    return PrintWithSumatra(filePath, printerName, isDuplex, copies);
                }
                else
                {
                    // [备用方案] 如果没找到工具，或者文件格式不支持(如Word)，尝试用系统默认方式 (printto)
                    // 缺点：依赖用户电脑安装了支持 printto 的软件 (如 Adobe Reader, Word)，且可能弹出窗口
                    if (isWordDoc)
                    {
                        System.Diagnostics.Debug.WriteLine("[提示] 检测到 Word 文档，跳过 SumatraPDF，使用系统 Shell 调用 Word/WPS 打印。");
                    }
                    else
                    {
                        System.Diagnostics.Debug.WriteLine("[警告] 未找到 SumatraPDF.exe，回退到系统默认打印，可能不稳定。");
                    }
                    return PrintWithSystemShell(filePath, printerName, copies);
                }
            });
        }

        /// <summary>
        /// 调用 SumatraPDF 进行打印
        /// </summary>
        /// <param name="filePath">文件路径</param>
        /// <param name="printerName">打印机名称</param>
        /// <param name="isDuplex">是否双面</param>
        /// <param name="copies">打印份数</param>
        /// <returns></returns>
        private bool PrintWithSumatra(string filePath, string printerName, bool isDuplex, int? copies)
        {
            bool allSuccess = true;

            // [关键修改] 外层循环控制份数，确保每一份都是独立的打印任务
            for (int i = 0; i < copies; i++)
            {
                if (!PrintWithSumatraSingle(filePath, printerName, isDuplex))
                {
                    allSuccess = false;
                    // 如果第一次就失败，后续的大概率也会失败，直接中断
                    if (i == 0) break;
                }

                // 如果打印多份，稍微间隔一下，避免瞬间塞满打印队列导致顺序错乱
                if (copies > 1 && i < copies - 1)
                {
                    System.Threading.Thread.Sleep(500);
                }
            }

            return allSuccess;
        }


        /// <summary>
        /// 执行单次 SumatraPDF 打印 (只打印 1 份)
        /// </summary>
        private bool PrintWithSumatraSingle(string filePath, string printerName, bool isDuplex)
        {
            try
            {
                // 1. 构建 print-settings 参数列表
                List<string> settingsList = new List<string>();

                if (isDuplex) settingsList.Add("duplexlong");

                // [注意] 这里不再添加 "Nx" (份数) 参数，因为我们在外层通过循环来控制份数了
                // 这样能强制实现 "逐份打印" (Collated)

                string settingsArg = "";
                if (settingsList.Count > 0)
                {
                    settingsArg = $"-print-settings \"{string.Join(",", settingsList)}\"";
                }

                var info = new ProcessStartInfo();
                info.FileName = _toolPath;
                info.Arguments = $"-print-to \"{printerName}\" -silent {settingsArg} -exit-on-print \"{filePath}\"";

                info.CreateNoWindow = true;
                info.WindowStyle = ProcessWindowStyle.Hidden;
                info.UseShellExecute = false;

                using (var p = Process.Start(info))
                {
                    if (p == null) return false;

                    // 等待退出
                    bool exited = p.WaitForExit(10000);
                    if (!exited)
                    {
                        try { p.Kill(); } catch { }
                        return false;
                    }
                    return p.ExitCode == 0;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[SumatraPDF 打印失败] {ex.Message}");
                Logger.Error($"[SumatraPDF 打印失败] {ex.Message}");
                return false;
            }
        }


        /// <summary>
        /// 使用系统默认关联程序 (Shell Execute) 进行打印
        /// 这里的 copies 需要通过循环实现
        /// </summary>
        private bool PrintWithSystemShell(string filePath, string printerName, int? copies)
        {
            bool allSuccess = true;

            int count = copies ?? 1;
            if (count < 1) count = 1;

            // 循环调用来实现多份打印
            for (int i = 0; i < count; i++)
            {
                if (!PrintWithSystemShellSingle(filePath, printerName))
                {
                    allSuccess = false;
                    // 如果第一次就失败（比如没安装Word），直接中断循环
                    if (i == 0) break;
                }

                // 如果打印多份，稍微延迟一下，避免瞬间发起太多进程导致 Word 卡死或打印队列顺序错乱
                if (count > 1 && i < count - 1)
                {
                    System.Threading.Thread.Sleep(1500);
                }
            }

            return allSuccess;
        }

        /// <summary>
        /// 使用系统默认关联程序 (Shell Execute) 进行打印
        /// 适用于没有集成工具的场景
        /// </summary>
        private bool PrintWithSystemShellSingle(string filePath, string printerName)
        {
            try
            {
                // 拦截不支持的格式 (压缩包不能直接打印)
                string ext = Path.GetExtension(filePath).ToLower();
                if (ext == ".zip" || ext == ".rar" || ext == ".7z")
                {
                    System.Diagnostics.Debug.WriteLine($"[打印跳过] 无法直接打印压缩包: {filePath}");
                    return false;
                }

                var info = new ProcessStartInfo();
                info.FileName = filePath;

                // [关键动作] 使用 "printto" 动词
                // 这会调用文件类型关联的默认程序 (如 Adobe Reader) 的打印命令
                info.Verb = "printto";
                info.Arguments = $"\"{printerName}\"";

                info.CreateNoWindow = true;
                info.WindowStyle = ProcessWindowStyle.Hidden;
                info.UseShellExecute = true; // 必须开启 ShellExecute

                using (var p = Process.Start(info))
                {
                    // 只是发送指令，不需要等待程序完全退出 (因为有些阅读器打印完不会关)
                    // WaitForInputIdle 等待程序初始化完成并开始处理消息
                    if (p != null)
                    {
                        p.WaitForInputIdle(5000);
                    }
                    return true;
                }
            }
            catch (Win32Exception winEx)
            {
                // [常见错误] 捕获无关联异常
                // 原因：系统中没有安装支持打印该类型文件的软件，或者默认程序(如Edge)不支持 printto
                System.Diagnostics.Debug.WriteLine($"[系统打印失败] 无关联程序或不支持打印命令: {winEx.Message}");
                Logger.Error($"[系统打印失败] 无关联程序或不支持打印命令: {winEx.Message}");

                // 在调试模式下弹窗提醒，生产环境建议记录日志
                // MessageBox.Show($"无法打印文件 {Path.GetFileName(filePath)}。\n原因：系统中没有安装支持该文件的打印程序（如 Adobe Reader）。", "打印错误");

                return false;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[系统打印异常] {ex.Message}");
                Logger.Error($"[系统打印异常] {ex.Message}");
                return false;
            }
        }


    }
}
