using System;
using System.Collections.Generic;
using System.Linq;
using System.Printing;
using System.Text;
using System.Threading.Tasks;

namespace PrintApp.Models
{
    public class PrinterCheckResult
    {
        public bool IsAvailable { get; set; }
        public string Reason { get; set; }
        public PrintQueueStatus Status { get; set; }
    }


    public class PrinterDispatchCheckResult
    {
        public bool CanDispatch { get; set; }
        public string Status { get; set; }      // 正常 / 故障 / 未知
        public string Reason { get; set; }      // 不可派发原因
        public PrintQueueStatus? QueueStatus { get; set; }
        public static PrinterDispatchCheckResult Ok()
        {
            return new PrinterDispatchCheckResult
            {
                CanDispatch = true,
                Status = "正常"
            };
        }


        public static PrinterDispatchCheckResult Fail(string reason, PrintQueueStatus? status = null)
        {
            return new PrinterDispatchCheckResult
            {
                CanDispatch = false,
                Status = "故障",
                Reason = reason,
                QueueStatus = status
            };
        }

    }


}
