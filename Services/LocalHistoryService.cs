using Newtonsoft.Json;
using PrintApp.Model;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace PrintApp.Services
{
    /// <summary>
    /// 本地历史记录服务
    /// 功能：将已完成的订单保存到本地 JSON 文件
    /// </summary>
    public class LocalHistoryService
    {
        private readonly string _historyPath;

        public LocalHistoryService()
        {
            // 存放在运行目录下的 History 文件夹
            _historyPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "History");
            if (!Directory.Exists(_historyPath))
            {
                Directory.CreateDirectory(_historyPath);
            }
        }

        /// <summary>
        /// 保存完成的订单到当天日志
        /// </summary>
        public void SaveCompletedOrder(PrintOrder order)
        {
            if (order == null) return;

            try
            {
                // 文件名：2023-10-27.json
                string fileName = $"{DateTime.Now:yyyy-MM-dd}.json";
                string filePath = Path.Combine(_historyPath, fileName);

                // [新增] 清理旧文件，确保只保留当天记录
                CleanupOldFiles(fileName);

                List<PrintOrder> dailyList = new List<PrintOrder>();

                // 1. 读取现有记录
                if (File.Exists(filePath))
                {
                    string json = File.ReadAllText(filePath, Encoding.UTF8);
                    dailyList = JsonConvert.DeserializeObject<List<PrintOrder>>(json) ?? new List<PrintOrder>();
                }

                // 2. 更新或追加
                // 检查是否已存在该订单（防止重复写入）
                var existing = dailyList.FirstOrDefault(o => o.OrderId == order.OrderId);
                if (existing != null)
                {
                    dailyList.Remove(existing); // 移除旧的
                }
                dailyList.Insert(0, order); // 插入到最前面（倒序）

                // 3. 写入文件
                // 使用缩进格式，方便人工查看
                string output = JsonConvert.SerializeObject(dailyList, Formatting.Indented);
                File.WriteAllText(filePath, output, Encoding.UTF8);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[History] 保存本地记录失败: {ex.Message}");
            }
        }

        /// <summary>
        /// 清理非当天的历史文件
        /// </summary>
        private void CleanupOldFiles(string currentFileName)
        {
            try
            {
                DirectoryInfo dir = new DirectoryInfo(_historyPath);
                foreach (var file in dir.GetFiles("*.json"))
                {
                    // 如果文件名不是今天的文件，就删除
                    if (!file.Name.Equals(currentFileName, StringComparison.OrdinalIgnoreCase))
                    {
                        try
                        {
                            file.Delete();
                        }
                        catch { /* 忽略占用错误 */ }
                    }
                }
            }
            catch { }
        }

        /// <summary>
        /// 读取当天的本地记录 
        /// </summary>
        public List<PrintOrder> LoadTodayHistory()
        {
            try
            {
                string fileName = $"{DateTime.Now:yyyy-MM-dd}.json";
                string filePath = Path.Combine(_historyPath, fileName);

                if (File.Exists(filePath))
                {
                    string json = File.ReadAllText(filePath, Encoding.UTF8);
                    return JsonConvert.DeserializeObject<List<PrintOrder>>(json);
                }
            }
            catch { }
            return new List<PrintOrder>();
        }
    }
}
