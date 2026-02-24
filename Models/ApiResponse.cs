using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace PrintApp.Models
{
    /// <summary>
    /// API 通用响应包装类
    /// </summary>
    /// <typeparam name="T">实际数据类型</typeparam>
    public class ApiResponse<T>
    {
        /// <summary>
        /// 状态码 (200表示成功)
        /// </summary>
        public int Code { get; set; }

        /// <summary>
        /// 错误信息或提示消息
        /// </summary>
        public string Message { get; set; }

        /// <summary>
        /// 实际业务数据
        /// </summary>
        public T Data { get; set; }

        /// <summary>
        /// 是否成功
        /// </summary>
        public bool IsSuccess => Code == 200;
    }
}
