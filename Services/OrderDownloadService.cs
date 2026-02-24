using PrintApp.Model;
using PrintApp.Utils;
using SharpCompress.Archives;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;

namespace PrintApp.Services
{
    /// <summary>
    /// 订单文件下载服务
    /// 功能：从阿里云 OSS 下载文件并按目录结构保存，支持自动解压 ZIP
    /// </summary>
    public class OrderDownloadService
    {
        private static readonly HttpClient _httpClient = new HttpClient();

        public async Task<bool> DownloadOrderFilesAsync(PrintOrder order, string baseSavePath, Func<OrderFileDetail, Task> onFileDownloaded = null)
        {
            if (order == null || string.IsNullOrEmpty(baseSavePath)) return false;

            // 如果订单包含封箱单URL，将其作为普通文件加入列表，统一走下载流程
            TryAddBoxDetailToFileList(order);

            try
            {
                // 1. 构建本地存储目录: [保存路径]\[当前日期]\[订单编号]
                DateTime folderDate = order.CreateTime == DateTime.MinValue ? DateTime.Now : order.CreateTime;
                string dateFolder = folderDate.ToString("yyyy-MM-dd");
                string orderFullPath = Path.Combine(baseSavePath, dateFolder, order.OrderId);

                if (!Directory.Exists(orderFullPath))
                {
                    Directory.CreateDirectory(orderFullPath);
                }

                order.SourceFilePath = orderFullPath;
                bool allFilesSuccess = true;

                // 用于存储解压后的新文件列表
                //var newFiles = new List<OrderFileDetail>();
                //var filesToRemove = new List<OrderFileDetail>();

                // 2. 遍历文件列表进行下载 (使用 for 循环以支持修改集合)
                foreach (var file in order.Files)
                {
                    if (string.IsNullOrEmpty(file.FilePath) || !file.FilePath.StartsWith("http")) continue;

                    string fileNameFromUrl = Path.GetFileName(new Uri(file.FilePath).LocalPath);
                    string saveFileName = !string.IsNullOrEmpty(fileNameFromUrl) ? fileNameFromUrl : file.FileName;
                    if (!Path.HasExtension(saveFileName) && Path.HasExtension(file.FileName)) saveFileName = file.FileName;

                    string localFilePath = Path.Combine(orderFullPath, saveFileName);

                    // 初始化子文件列表
                    file.ExtractedFilePaths = new List<string>();
                    // 重置错误信息
                    file.ErrorMessage = null;

                    try
                    {
                        // 1. 下载
                        if (!File.Exists(localFilePath) || new FileInfo(localFilePath).Length == 0)
                        {
                            //file.PrintStatus = 0;
                            byte[] fileData = await _httpClient.GetByteArrayAsync(file.FilePath);
                            using (FileStream fs = new FileStream(localFilePath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, true))
                            {
                                await fs.WriteAsync(fileData, 0, fileData.Length);
                            }
                        }

                        file.DownloadStatus = 2;
                        if (onFileDownloaded != null) await onFileDownloaded(file);

                        // 2. 解压处理
                        // 如果是压缩包，解压并记录子文件；如果不是，子文件就是它自己
                        if (IsArchiveFile(localFilePath))
                        {
                            var extractedFiles = await ExtractArchiveIfNeeded(localFilePath, orderFullPath);
                            // 将解压出来的文件路径存入当前文件对象的属性中
                            if (extractedFiles != null)
                            {
                                file.ExtractedFilePaths.AddRange(extractedFiles);
                            }
                        }
                        else
                        {
                            // 普通文件，路径就是自己
                            file.ExtractedFilePaths.Add(localFilePath);
                        }
                    }
                    catch(Exception ex)
                    {
                        file.DownloadStatus = 1;// 待下载"下载失败";
                        allFilesSuccess = false;
                        Logger.Error($"文件下载失败。订单号: {order.OrderId}, 文件名: {file.FileName}, URL: {file.FilePath}");
                        file.ErrorMessage = $"文件下载失败，请检查文件下载地址是否正确";
                    }

                }

                if (allFilesSuccess)
                {
                    order.DownLoadStatus = "1";
                    return true;
                }

                return false;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// 检查并添加封箱单到文件列表
        /// </summary>
        private void TryAddBoxDetailToFileList(PrintOrder order)
        {
            if (!string.IsNullOrWhiteSpace(order.BoxDetailUrl))
            {
                if (order.Files == null) order.Files = new List<OrderFileDetail>();

                // 防止重复添加 (根据URL判断)
                bool exists = order.Files.Any(f => f.FilePath == order.BoxDetailUrl);
                if (!exists)
                {
                    // 尝试从 URL 提取后缀，默认为 .docx
                    string ext = ".docx";
                    try
                    {
                        string urlExt = Path.GetExtension(new Uri(order.BoxDetailUrl).LocalPath);
                        if (!string.IsNullOrEmpty(urlExt)) ext = urlExt;
                    }
                    catch { }

                    int? printStatus = 0;
                    var statuses = order.Files.Select(f => f.PrintStatus).Distinct().ToList();

                    if (statuses.Count == 1)
                    {
                        // 所有状态一致
                        printStatus = statuses[0].Value;
                    }
                    else
                    {
                        // 有不一致
                        printStatus = statuses.GroupBy(s => s).Where(g => g.Count() == 1).Select(g => g.Key).FirstOrDefault();
                    }

                    order.Files.Add(new OrderFileDetail
                    {
                        Index = order.Files.Count + 1,
                        FileName = $"封箱单{ext}", // 命名为封箱单，方便识别
                        FilePath = order.BoxDetailUrl,
                        DownloadStatus = order.DownLoadStatus == "已下载" ? 2 : 1, // 初始状态
                        PrintNum=1,
                        BeColour="1",
                        BeDouble="1",
                        PaperNum=1,
                        Specifications="1",
                        PrintStatus= printStatus
                        // 可以加个标识字段，如果模型支持的话
                    });
                }
            }
        }

        /// <summary>
        /// 判断是否为压缩文件
        /// </summary>
        private bool IsArchiveFile(string filePath)
        {
            var ext = Path.GetExtension(filePath).ToLower();
            return ext == ".zip" || ext == ".rar" || ext == ".7z" || ext == ".tar" || ext == ".gz";
        }

        /// <summary>
        /// [核心修改] 通用解压方法
        /// </summary>
        private async Task<List<string>> ExtractArchiveIfNeeded(string filePath, string extractPath)
        {
            var extractedFiles = new List<string>();
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath)) return extractedFiles;

            string ext = Path.GetExtension(filePath).ToLower();

            try
            {
                //另启线程解压
                await Task.Run(() =>
                {
                    // 1. 处理 ZIP (原生支持)
                    if (ext == ".zip")
                    {
                        using (ZipArchive archive = ZipFile.OpenRead(filePath))
                        {
                            foreach (ZipArchiveEntry entry in archive.Entries)
                            {
                                if (string.IsNullOrEmpty(entry.Name)) continue;

                                string destinationPath = Path.Combine(extractPath, entry.FullName);
                                string destinationDir = Path.GetDirectoryName(destinationPath);
                                if (!Directory.Exists(destinationDir)) Directory.CreateDirectory(destinationDir);

                                entry.ExtractToFile(destinationPath, true);
                                extractedFiles.Add(destinationPath);
                            }
                        }
                    }
                    // 2. 处理 RAR / 7Z / TAR (需要 SharpCompress 库)
                    else if (ext == ".rar" || ext == ".7z" || ext == ".tar" || ext == ".gz")
                    {
                        using (var archive = SharpCompress.Archives.ArchiveFactory.Open(filePath))
                        {
                            foreach (var entry in archive.Entries)
                            {
                                if (!entry.IsDirectory)
                                {
                                    entry.WriteToDirectory(extractPath, new SharpCompress.Common.ExtractionOptions()
                                    {
                                        ExtractFullPath = true,
                                        Overwrite = true
                                    });
                                    extractedFiles.Add(Path.Combine(extractPath, entry.Key));
                                }
                            }
                        }


                        // 如果没有安装库，记录日志或提示
                        System.Diagnostics.Debug.WriteLine($"[警告] 暂不支持解压 {ext} 格式，请安装 SharpCompress 库。");
                    }
                });
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"解压失败: {ex.Message}");
            }

            return extractedFiles;
        }

        /// <summary>
        /// 为已下载的订单恢复文件列表
        /// </summary>
        /// <param name="order"></param>
        /// <param name="baseSavePath"></param>
        public void PopulateLocalFilePaths(PrintOrder order, string baseSavePath)
        {
            if (order == null || string.IsNullOrEmpty(baseSavePath)) return;

            // 恢复时也要把 BoxDetailUrl 加入列表，否则界面上看不到封箱单
            TryAddBoxDetailToFileList(order);
            try
            {
                // 1. 重构路径
                DateTime folderDate = order.CreateTime == DateTime.MinValue ? DateTime.Now : order.CreateTime;
                string dateFolder = folderDate.ToString("yyyy-MM-dd");
                string orderFullPath = Path.Combine(baseSavePath, dateFolder, order.OrderId);

                order.SourceFilePath = orderFullPath; // 恢复主路径

                if (!Directory.Exists(orderFullPath)) return; // 本地文件丢失

                foreach (var file in order.Files)
                {
                    // 初始化列表
                    file.ExtractedFilePaths = new List<string>();

                    // 推算文件名
                    string fileNameFromUrl = "";
                    if (!string.IsNullOrEmpty(file.FilePath) && file.FilePath.StartsWith("http"))
                    {
                        try { fileNameFromUrl = Path.GetFileName(new Uri(file.FilePath).LocalPath); } catch { }
                    }
                    string saveFileName = !string.IsNullOrEmpty(fileNameFromUrl) ? fileNameFromUrl : file.FileName;
                    if (!Path.HasExtension(saveFileName) && Path.HasExtension(file.FileName)) saveFileName = file.FileName;

                    string localFilePath = Path.Combine(orderFullPath, saveFileName);

                    if (IsArchiveFile(localFilePath))
                    {
                        // 如果是压缩包，我们需要知道它解压出了哪些文件
                        // 方法：快速读取 zip 目录 (Read Mode)，查看里面有哪些文件
                        // 且检查这些文件是否在本地存在
                        try
                        {
                            if (Path.GetExtension(localFilePath).Equals(".zip", StringComparison.OrdinalIgnoreCase) && File.Exists(localFilePath))
                            {
                                using (ZipArchive archive = ZipFile.OpenRead(localFilePath))
                                {
                                    foreach (ZipArchiveEntry entry in archive.Entries)
                                    {
                                        if (string.IsNullOrEmpty(entry.Name)) continue;
                                        // 排除 __MACOSX 等系统文件夹
                                        if (entry.FullName.Contains("__MACOSX") || entry.Name.StartsWith(".")) continue;

                                        string potentialPath = Path.Combine(orderFullPath, entry.FullName);
                                        // 只有当文件真实存在时才添加
                                        if (File.Exists(potentialPath))
                                        {
                                            file.ExtractedFilePaths.Add(potentialPath);
                                        }
                                    }
                                }
                            }
                            // 如果是 rar/7z，需要对应的库支持读取列表，逻辑同上
                        }
                        catch { /* 读取失败忽略 */ }
                    }
                    else
                    {
                        // 普通文件
                        if (File.Exists(localFilePath))
                        {
                            file.ExtractedFilePaths.Add(localFilePath);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("恢复文件路径失败: " + ex.Message);
            }
        }

    }
}
