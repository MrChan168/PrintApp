using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace PrintApp.Model
{
    /// <summary>
    /// 订单主表实体类
    /// 包含订单的基本信息及文件列表
    /// </summary>
    public class PrintOrder
    {
        /// <summary>
        /// 列表显示序号
        /// </summary>
        public int Index { get; set; }

        /// <summary>
        /// 订单唯一编号 (例如：1000000001)
        /// </summary>
        public string OrderId { get; set; }

        /// <summary>
        /// 订单当前状态 (0:待接单, 1:已接单 3:打印完成)
        /// </summary>
        public int OrderState { get; set; }

        /// <summary>
        /// 下单时间
        /// </summary>
        public DateTime CreateTime { get; set; }

        /// <summary>
        /// 封箱打印文件
        /// </summary>
        public string BoxDetailUrl { get; set; }

        /// <summary>
        /// 源文件包下载状态 (未下载, 已下载)
        /// </summary>
        public string DownLoadStatus { get; set; }

        /// <summary>
        /// 客户或客服备注信息
        /// </summary>
        public string CustomerRemark { get; set; }

        /// <summary>
        /// 分配的打印机名称 (例如：1号机)
        /// </summary>
        public string PrinterName { get; set; }

        /// <summary>
        /// 订单总实际打印张数
        /// </summary>
        public int? ActualPages { get; set; }

        /// <summary>
        /// 本地源文件存储路径 (用于打开文件夹功能)
        /// </summary>
        public string SourceFilePath { get; set; }

        /// <summary>
        /// 订单包含的文件明细列表
        /// </summary>
        public List<OrderFileDetail> Files { get; set; } = new List<OrderFileDetail>();

        public string OrderStateStr { get { switch (OrderState) { case 1: return "已接单"; case 3: return "打印完成"; default: return "待接单"; } } }
        public string DownloadStatusStr { get => DownLoadStatus == "1" ? "已下载" : "未下载"; }
        public int ActualPagesValue { get => ActualPages ?? 0; set => ActualPages = value; }

        /// <summary>
        /// 订单总页数计算属性
        /// 逻辑：遍历所有文件，如果有 TaskDetails 则累加 (文档页数*份数)，否则累加 (PaperNum*PrintNum)
        /// </summary>
        public int TotalPages
        {
            get
            {
                if (Files == null || Files.Count == 0)
                    return 0;

                int total = Files.Sum(f =>
                {
                    // 1. 有任务明细（组合文件）
                    if (f.TaskDetails != null && f.TaskDetails.Count > 0)
                    {
                        return f.TaskDetails.Sum(t => t.DocumentPages * t.PrintNum);
                    }

                    // 2. 普通文件或封箱单
                    return (f.PaperNum ?? 0) * (f.PrintNum ?? 0);
                });

                // 3. 每个订单固定减去 1 页封箱单
                return Math.Max(0, total - 1);
            }
        }


        // 辅助属性：获取订单的主规格 (取第一个文件的规格)
        public string MainSpec => Files != null && Files.Count > 0 ? Files[0].Spec : "A4";
    }
}
