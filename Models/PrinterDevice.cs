using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace PrintApp.Model
{
    /// <summary>
    /// 打印机设备实体类
    /// 包含设备状态、配置信息及管理状态
    /// </summary>
    public class PrinterDevice
    {
        // --- 1. 接口返回的原始字段 ---

        public int Id { get; set; }

        /// <summary>
        /// 设备名称 (对应之前的 DisplayName)
        /// </summary>
        public string EquipmentName { get; set; }

        /// <summary>
        /// 打印规格 (例如: "A4")
        /// </summary>
        public string PrintSpec { get; set; } = "A4";

        /// <summary>
        /// 打印颜色 (1:黑白 2:彩色)
        /// </summary>
        public int PrintColor { get; set; } = 1;

        /// <summary>
        /// 打印状态 (1:空闲 2:打印中 3:故障)
        /// </summary>
        public int PrintStatus { get; set; }

        /// <summary>
        /// 故障信息
        /// </summary>
        public string FaultInfo { get; set; }

        /// <summary>
        /// 打印单量 (对应之前的 TotalPrintedOrders)
        /// </summary>
        public int PrintOrderNumber { get; set; }

        /// <summary>
        /// 设备状态 (1:闲置 2:禁用 3:工作中 4:故障)
        /// </summary>
        public int EquipmentStatus { get; set; }

        /// <summary>
        /// 是否启用 ("1":启用, "2":禁用)
        /// </summary>
        public string IsEnable { get; set; }

        /// <summary>
        /// 打印速度 (字符串类型, 例如 "60")
        /// </summary>
        public string PrintSpeedStr { get; set; } // 映射 json: printSpeed


        // --- 2. 本地扩展/兼容属性 (用于 UI 绑定和逻辑适配) ---

        private bool _isDoubleSidedSupported = true;
        /// <summary>
        /// 全局开关，代表这台机器硬件是否支持双面
        /// </summary>
        public bool IsDoubleSidedSupported
        {
            get => _isDoubleSidedSupported;
            set
            {
                if (_isDoubleSidedSupported == value)
                    return; // 防止重复触发

                _isDoubleSidedSupported = value;

                if (string.IsNullOrWhiteSpace(DispatchRules))
                    DispatchRules = "";

                // 当前颜色（彩色 / 黑白）
                string color = ConfigColor;

                // 拆分规则列表
                List<string> rules = DispatchRules.Split(';').ToList();

                if (!value)
                {
                    //  选择 false：删除所有包含“双面”的规则
                    rules = rules
                        .Where(r => !r.Contains("双面"))
                        .ToList();

                    DispatchRules = string.Join(";", rules);
                }
                else
                {
                    // ✔ 选择 true：如果没有双面规则，则自动添加
                    // 方案：扫描单面规则，生成对应双面规则

                    var singleSideRules = rules.Where(r => r.Contains("单面")).ToList();

                    foreach (var single in singleSideRules)
                    {
                        // 单面规则格式:  A3:彩色:单面
                        var parts = single.Split(':');
                        if (parts.Length != 3)
                            continue;

                        string size = parts[0];
                        string c = parts[1];  // 当前颜色（已经在外面统一过）
                        string newRule = $"{size}:{c}:双面";

                        if (!rules.Contains(newRule))
                            rules.Add(newRule);
                    }

                    DispatchRules = string.Join(";", rules);
                }
            }
        }


        /// <summary>
        /// 上次上报打印速度的日期
        /// </summary>
        public DateTime LastSpeedReportDate { get; set; } = DateTime.MinValue;
        /// <summary>
        /// 当日已打印订单数 (用于卡片显示)
        /// </summary>
        public int DailyPrintedCount { get; set; }
        /// <summary>
        /// 当然已打印页数
        /// </summary>
        public int DailyPrintedPages { get; set; }
        /// <summary>
        /// 上次重置计数的日期 (用于判断是否跨天)
        /// </summary>
        public DateTime LastResetDate { get; set; } = DateTime.MinValue;

        /// <summary>
        /// 每日打印时长
        /// </summary>
        public double DailyWorkSeconds { get; set; }
        public string SystemDriverName { get; set; } // 本地驱动名 (需保留用于打印控制)
        public string AliasName { get; set; }        // 别名 (本地备注)
        public bool IsManaged { get; set; }          // 是否已添加 (本地逻辑)

        // [兼容] 显示名称 -> 映射 EquipmentName
        public string DisplayName
        {
            get => EquipmentName;
            set => EquipmentName = value;
        }

        // [兼容] 纸张规格 -> 映射 PrintSpec
        public string ConfigPaper
        {
            get
            {
                if (string.IsNullOrEmpty(DispatchRules)) return "";
                var papers = DispatchRules.Split(';')
                    .Select(r => r.Split(':')[0]) // 提取纸张部分
                    .Distinct()
                    .ToList();
                return string.Join(",", papers);
            }
            set
            {
                // 设置时，重构 DispatchRules
                // 假设当前颜色配置是 ConfigColor (比如 "黑白")
                // 我们为每个新选的纸张生成一条规则: "纸张:当前颜色:单面"
                // 这是一种简化的策略，能满足大多数单选颜色+多选纸张的场景
                if (string.IsNullOrEmpty(value))
                {
                    DispatchRules = "";
                    return;
                }

                string color = ConfigColor; // 获取当前颜色设置
                var newPapers = value.Split(',');
                var newRules = new List<string>();

                foreach (var paper in newPapers)
                {
                    // 默认生成单面和双面规则? 或者只生成单面? 
                    // 根据图片需求，似乎纸张是多选，颜色是单选。
                    // 假设选中了A3, A4，颜色选了黑白。那就生成:
                    // A3:黑白:单面; A3:黑白:双面; A4:黑白:单面; A4:黑白:双面
                    //if (!IsDoubleSidedSupported)
                    //{
                    //    newRules.Add($"{paper}:{color}:单面");
                    //}
                    //else
                    {
                        newRules.Add($"{paper}:{color}:双面");
                    }
                }

                DispatchRules = string.Join(";", newRules);
            }
        }

        // [兼容] 颜色模式 -> 映射 PrintColor (0/1 转 字符串)
        public string ConfigColor
        {
            get => PrintColor == 2 ? "彩色" : "黑白";
            set
            {

                if (string.IsNullOrEmpty(value))
                {
                    DispatchRules = "";
                    return;
                }
                PrintColor = value == "彩色" ? 2 : 1;

                string color = ConfigColor; // 获取当前颜色设置

                if (!string.IsNullOrEmpty(DispatchRules))
                {
                    // 先规范为只包含“彩色”“黑白”
                    DispatchRules = DispatchRules
                        .Replace("彩色", color)
                        .Replace("黑白", color);
                }
            }
        }

        // [新增] 单双面属性
        public string ConfigDouble
        {
            get
            {
                return IsDoubleSidedSupported ? "双面" : "单面";
            }
        }

        public string Status { get; set; }


        // [兼容] 是否禁用 -> 映射 IsEnable ("0"/"1" 转 bool)
        public bool IsDisabled
        {
            get => IsEnable == "1";
            set => IsEnable = value ? "1" : "2";
        }

        // [兼容] 打印总数 -> 映射 PrintOrderNumber
        public int TotalPrintedOrders
        {
            get => PrintOrderNumber;
            set => PrintOrderNumber = value;
        }

        // [兼容] 打印速度 -> 映射 PrintSpeedStr (string 转 int)
        public int PrintSpeed
        {
            get
            {
                int.TryParse(PrintSpeedStr, out int speed);
                return speed > 0 ? speed : 60; // 默认60
            }
            set => PrintSpeedStr = value.ToString();
        }

        // [兼容] 分单规则字符串 (用于表格显示)
        // 自动将 Spec 和 Color 组合成 "A4:黑白" 格式
        public string DispatchRules { get; set; } = "A4:黑白:双面";

        /// <summary>
        /// 当前正在执行的任务信息 
        /// </summary>
        public string CurrentTaskInfo { get; set; }

        /// <summary>
        /// 当前锁定的规格 (A3/A4)，为空表示未锁定
        /// </summary>
        public string CurrentLockedSpec { get; set; }

        /// <summary>
        /// 最后一次打印结束的时间 (用于计算30分钟空闲)
        /// </summary>
        public DateTime LastPrintTime { get; set; } = DateTime.MinValue;

        // --- 辅助方法：解析规则字符串 ---
        private string GetRulePart(int partIndex, string defaultValue)
        {
            if (string.IsNullOrEmpty(DispatchRules)) return defaultValue;
            var firstRule = DispatchRules.Split(';')[0]; // 取第一条规则
            var parts = firstRule.Split(':');
            return parts.Length > partIndex ? parts[partIndex] : defaultValue;
        }

        private void UpdateRulePart(int partIndex, string newValue)
        {
            var rules = (DispatchRules ?? "").Split(';').ToList();
            if (rules.Count == 0) rules.Add("A4:黑白:单面");

            for (int i = 0; i < rules.Count; i++)
            {
                var rule = rules[i];
                if (string.IsNullOrWhiteSpace(rule)) continue;

                var parts = rule.Split(':').ToList();
                while (parts.Count < 3) parts.Add(""); // 补齐

                // [修改] 如果是修改颜色(index=1)，则更新所有规则的颜色
                // 如果是修改单双面(index=2)，也更新所有
                // 只有纸张规格(index=0)修改时，可能涉及增加新规则，但这里只处理“更新现有规则”
                parts[partIndex] = newValue;

                rules[i] = string.Join(":", parts);
            }

            DispatchRules = string.Join(";", rules);
        }
    }
}
