using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace PrintApp.Utils
{
    public static class Logger
    {
        private static readonly object _lock = new object();
        private static readonly string LogDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Logs");
        private const int LogRetentionDays = 5;//日志最多记录5天

        static Logger()
        {
            try
            {
                if (!Directory.Exists(LogDir))
                    Directory.CreateDirectory(LogDir);

                CleanupOldLogs();
            }
            catch { }
        }

        public static void Info(string message) => WriteLog("INFO", message);
        public static void Warn(string message) => WriteLog("WARN", message);
        public static void Error(string message) => WriteLog("ERROR", message);

        public static void Error(Exception ex) => WriteLog("ERROR", ex.ToString());
        public static void Error(string msg, Exception ex) => WriteLog("ERROR", $"{msg}\r\n{ex}");

        private static void WriteLog(string level, string message)
        {
            try
            {
                string logFile = Path.Combine(LogDir, $"{DateTime.Now:yyyy-MM-dd}.log");
                string logLine = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}{Environment.NewLine}";

                lock (_lock)
                {
                    File.AppendAllText(logFile, logLine, Encoding.UTF8);
                }
            }
            catch
            {
                // 如果日志写入失败，不抛异常避免主流程崩溃
            }
        }

        private static void CleanupOldLogs()
        {
            try
            {
                var files = Directory.GetFiles(LogDir, "*.log");

                foreach (var file in files)
                {
                    var createTime = File.GetCreationTime(file);

                    if ((DateTime.Now - createTime).TotalDays > LogRetentionDays)
                    {
                        File.Delete(file);
                    }
                }
            }
            catch { }
        }
    }
}
