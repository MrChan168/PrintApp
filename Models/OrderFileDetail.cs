using SmartProduction.Core.Models.Order;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace PrintApp.Model
{
    /// <summary>
    /// 订单文件明细实体类
    /// 对应详情弹窗表格中的每一行数据
    /// </summary>
    public class OrderFileDetail
    {
        /// <summary>
        /// 【新增属性】用于在 UI 上显示具体的失败原因
        /// </summary>
        public string ErrorMessage { get; set; }
        /// <summary>
        /// 序号 (1, 2, 3...)
        /// </summary>
        public int Index { get; set; }

        /// <summary>
        /// 订单附件id
        /// </summary>
        public int Id { get; set; }

        /// <summary>
        /// 文件名称 (例如：化学试卷.pdf)
        /// </summary>
        public string FileName { get; set; }

        /// <summary>
        /// 班级名 (例如：高二1班)
        /// </summary>
        public string ClassName { get; set; }

        /// <summary>
        /// 单个文档的页数
        /// </summary>
        public int? PaperNum { get; set; }

        /// <summary>
        /// 需要打印的份数
        /// </summary>
        public int? PrintNum { get; set; }

        /// <summary>
        /// 打印特殊要求 (例如：A4-黑白-双面-长边翻页)
        /// </summary>
        public string PrintingRequirements
        {
            get
            {
                string doubleStr = BeDouble == "2" ? "双面" : "单面";
                return $"{TargetSpec}-{TargetColor}-{doubleStr}";
            }
            set { /* 兼容旧代码赋值，可留空 */ }
        }

        /// <summary>
        /// 当前文件的打印状态 (待下载, 已下载, 已打印)
        /// </summary>
        public int? PrintStatus { get; set; }

        /// <summary>
        /// 当前文件下载状态1：未下载，2已下载
        /// </summary>
        public int? DownloadStatus { get; set; }

        /// <summary>
        /// 实际已打印累计张数
        /// </summary>
        public int ActualPages { get; set; }

        /// <summary>
        /// 
        /// 已完成打印的实际已打印累计张数
        /// </summary>
        /// </summary>
        public int HistoryActualPages { get; set; }

        /// <summary>
        /// 文件路径
        /// </summary>
        public string FilePath { get; set; }

        /// <summary>
        /// 1-单面 2-双面
        /// </summary>
        public string BeDouble { get; set; }

        /// <summary>
        /// 1-黑白 2-彩色
        /// </summary>
        public string BeColour { get; set; }

        /// <summary>
        /// 1:A4, 2:A3, 3:B5, 4:8K, 5:16K
        /// </summary>
        public string Specifications { get; set; }


        public string PrintStatusStr
        {
            get
            {
                switch (PrintStatus)
                {
                    case 0:
                        return "未打印";
                    case 1:
                    case 2:
                        return "已打印";
                    default:
                        return "未知状态";
                }
            }
        }

        public string DownloadStatusStr
        {
            get
            {
                switch (DownloadStatus)
                {
                    case 1:
                        return "未下载";
                    case 2:
                        return "已下载";
                    default:
                        return "未知状态";
                }
            }
        }

        // 辅助属性：从需求字符串中解析规格 (A4/A3)
        public string Spec
        {
            get
            {
                if (string.IsNullOrEmpty(PrintingRequirements)) return "A4"; // 默认
                if (PrintingRequirements.Contains("A3")) return "A3";
                if (PrintingRequirements.Contains("B5")) return "B5";
                return "A4";
            }
        }

        /// <summary>
        /// 获取纸张规格文本 (用于分单匹配)
        /// </summary>
        public string TargetSpec
        {
            get
            {
                switch (Specifications)
                {
                    case "1": return "A4";
                    case "2": return "A3";
                    case "3": return "B5";
                    case "4": return "8K";
                    case "5": return "16K";
                    default: return "未知";
                }
            }
        }

        /// <summary>
        /// 获取色彩模式文本 (用于分单匹配)
        /// </summary>
        public string TargetColor
        {
            get => BeColour == "2" ? "彩色" : "黑白";
        }


        public string TargetDouble
        {
            get => BeDouble == "2" ? "双面" : "单面";
        }

        /// <summary>
        /// 存储解压后的子文件路径 (不对外显示) 
        /// </summary>
        public List<string> ExtractedFilePaths { get; set; } = new List<string>();

        public List<TaskDetail> TaskDetails { get; set; }

    }


}
