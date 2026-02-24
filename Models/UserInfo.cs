using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace PrintApp.Models
{
    /// <summary>
    /// 用户信息 (登录成功后返回)
    /// </summary>
    public class UserInfo
    {
        public string UserId { get; set; }
        public string UserName { get; set; }
        public string Token { get; set; } // 身份验证令牌
    }
}
