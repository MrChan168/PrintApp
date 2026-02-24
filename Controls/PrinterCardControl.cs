using PrintApp.Model;
using PrintApp.Utils;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Speech.Synthesis;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PrintApp
{
    /// <summary>
    /// 打印机卡片用户控件
    /// 功能：可视化展示单个打印机的状态、规格、故障信息，并提供禁用/启用开关
    /// </summary>
    public class PrinterCardControl : UserControl
    {
        private PrinterDevice _device;
        // 闪烁控制相关
        private Timer _blinkTimer;
        private Color _targetColor = Color.WhiteSmoke;
        private bool _isBlinkStateOn; // 当前闪烁状态(亮/暗)
        // UI 组件
        private Label lblIcon;      // 图标
        private Label lblName;      // 显示名称
        private Label lblStatusDot; // 状态指示灯
        private Label lblSpecTitle;    // 标题 "打印规格："
        private Label lblSpecValue;    // 值 "A4/A3"
        private Label lblColorTitle;   // 标题 "黑白/彩色："
        private Label lblColorValue;   // 值 "黑白/彩色"
        private Label lblStatusTitle;  // 标题 "状态："
        private Label lblStatusValue;  // 值 "空闲/打印中"
        private Label lblFault;     // 故障文本
        private Label lblPrinted;   // 打印计数
        private LinkLabel lnkToggle;// 禁用/启用操作链接
        private ToolTip toolTip; // 提示控件

        /// <summary>
        /// 当卡片状态发生改变时触发 (用于通知父窗体刷新统计)
        /// </summary>
        public event EventHandler StatusToggled;

        // 语音合成器
        private SpeechSynthesizer _speechSynthesizer;

        public PrinterCardControl(PrinterDevice device)
        {
            _device = device;

            this.Size = new Size(290, 210);
            this.BackColor = Color.White;
            this.Padding = new Padding(10);
            this.Cursor = Cursors.Default;

            _blinkTimer = new Timer();
            _blinkTimer.Tick += BlinkTimer_Tick;

            toolTip = new ToolTip();
            toolTip.AutoPopDelay = 5000;
            toolTip.InitialDelay = 500;
            toolTip.ReshowDelay = 500;
            toolTip.ShowAlways = true;

            // 初始化语音
            _speechSynthesizer = new SpeechSynthesizer();
            _speechSynthesizer.SetOutputToDefaultAudioDevice();

            InitializeUI();
            RefreshData();
        }

        /// <summary>
        /// 定时器触发事件：切换颜色实现闪烁
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void BlinkTimer_Tick(object sender, EventArgs e)
        {
            _isBlinkStateOn = !_isBlinkStateOn;

            // 亮状态显示目标色，暗状态显示浅灰色
            lblStatusDot.ForeColor = _isBlinkStateOn ? _targetColor : Color.White;
        }

        /// <summary>
        /// 重写销毁方法，防止定时器内存泄漏
        /// </summary>
        /// <param name="disposing"></param>
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_blinkTimer != null)
                {
                    _blinkTimer.Stop();
                    _blinkTimer.Dispose();
                }
            }
            base.Dispose(disposing);
        }

        private void InitializeUI()
        {
            // 2. [布局调整] 固定图标区域大小，防止 Emoji 渲染过宽遮挡文字
            lblIcon = new Label
            {
                Text = "🖨️",
                Font = new Font("Segoe UI Emoji", 24),
                AutoSize = false, // 关闭自动调整
                Size = new Size(60, 50), // 给定固定空间
                TextAlign = ContentAlignment.MiddleCenter,
                Location = new Point(10, 10)
            };

            // 3. [布局调整] 将名称向右移动 (x:60 -> x:85)
            lblName = new Label
            {
                Text = "设备名",
                Font = new Font("微软雅黑", 12, FontStyle.Bold),
                AutoSize = true,
                Location = new Point(80, 15)
            };

            // 4. [布局调整] 状态点始终靠右 (根据新的宽度计算)
            lblStatusDot = new Label
            {
                Text = "⚫", // 使用标准实心圆字符，支持变色
                Font = new Font("Segoe UI Emoji", 12),
                AutoSize = true,
                Location = new Point(this.Width - 35, 10), // 靠右对齐
                ForeColor = Color.Gray // 默认颜色
            };

            // 信息文本行 (保持原有纵向间距)
            int startX_Title = 15;
            int startX_Value = 95; // 值相对于标题的偏移
            int startY = 70; // 稍微下移一点，拉开标题距离
            int stepY = 28;//增加行间距

            // 打印规格
            lblSpecTitle = CreateTitleLabel(startX_Title, startY, "打印规格：");
            lblSpecValue = CreateValueLabel(startX_Value, startY);

            // 黑白/彩色
            lblColorTitle = CreateTitleLabel(startX_Title, startY + stepY, "黑白/彩色：");
            lblColorValue = CreateValueLabel(startX_Value, startY + stepY);

            // 状态
            lblStatusTitle = CreateTitleLabel(startX_Title, startY + stepY * 2, "状态：");
            lblStatusValue = CreateValueLabel(startX_Value, startY + stepY * 2);

            //故障信息
            lblFault = CreateInfoLabel(startY + stepY * 3);
            lblFault.ForeColor = Color.Red;
            lblFault.AutoEllipsis = true;

            // 底部区域
            int bottomY = this.Height - 30;
            lblPrinted = new Label
            {
                Text = "已打印: 0 单",
                Font = new Font("微软雅黑", 9, FontStyle.Underline),
                Location = new Point(10, bottomY),
                AutoSize = true,
                ForeColor = Color.DimGray
            };

            lnkToggle = new LinkLabel
            {
                Text = "禁用",
                // 靠右对齐
                Location = new Point(this.Width - 60, bottomY),
                AutoSize = true,
                LinkColor = Color.Black
            };

            lnkToggle.LinkClicked += (s, e) =>
            {
                _device.IsDisabled = !_device.IsDisabled;
                StatusToggled?.Invoke(this, EventArgs.Empty);
                RefreshData();
            };

            this.Controls.AddRange(new Control[] { lblIcon, lblName, lblStatusDot,  lblSpecTitle, lblSpecValue,
                lblColorTitle, lblColorValue,
                lblStatusTitle, lblStatusValue, lblFault, lblPrinted, lnkToggle });
        }

        private Label CreateInfoLabel(int y)
        {
            return new Label
            {
                Font = new Font("微软雅黑", 9),
                Location = new Point(10, y),
                AutoSize = false,
                Width = 270,
                Height = 22,
                TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = Color.FromArgb(64, 64, 64)
            };
        }

        private Label CreateTitleLabel(int x, int y, string text)
        {
            return new Label
            {
                Text = text,
                Font = new Font("微软雅黑", 9),
                Location = new Point(x, y),
                AutoSize = true,
                ForeColor = Color.FromArgb(100, 100, 100)
            };
        }

        private Label CreateValueLabel(int x, int y)
        {
            return new Label
            {
                Font = new Font("微软雅黑", 9),
                Location = new Point(x, y),
                AutoSize = false,
                Width = 180,
                Height = 19,
                TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = Color.FromArgb(64, 64, 64),
                AutoEllipsis = true
            };
        }

        /// <summary>
        /// 刷新卡片数据显示 (已更新以匹配新的图例状态)
        /// </summary>
        public void RefreshData()
        {
            if (_device == null) return;

            lblName.Text = _device.DisplayName;
            lblPrinted.Text = $"已打印: {_device.DailyPrintedCount} 单"; // 显示今日单量

            // [核心] 解析规则字符串，提取唯一的规格和颜色
            // 规则格式: "A4:黑白:单面;A3:彩色:双面"
            string rules = _device.DispatchRules ?? "";
            var papers = new HashSet<string>();
            var colors = new HashSet<string>();

            if (!string.IsNullOrEmpty(rules))
            {
                var ruleList = rules.Split(';');
                foreach (var r in ruleList)
                {
                    var parts = r.Split(':');
                    if (parts.Length >= 1) papers.Add(parts[0]); // A4
                    if (parts.Length >= 2) colors.Add(parts[1]); // 黑白
                }
            }
            // 用斜杠拼接
            string specText = papers.Count > 0 ? string.Join("/", papers) : "无";
            string colorText = colors.Count > 0 ? string.Join("/", colors) : "无";

            lblSpecValue.Text = specText;
            lblColorValue.Text = colorText;

            toolTip.SetToolTip(lblSpecValue, specText); // 悬停显示完整规格

            // 状态判断逻辑 + 闪烁控制
            bool enableBlink = false;
            int blinkInterval = 1000;

            // --- 状态判断逻辑更新 ---
            if (_device.IsDisabled)
            {
                lblStatusDot.ForeColor = Color.Gray;
                lblStatusValue.Text = "禁用";
                lblStatusValue.ForeColor = Color.Gray;
                lblFault.Text = "";
                lnkToggle.Text = "启用";
                _targetColor = Color.Gray;
            }
            else if (_device.Status == "故障")
            {
                lblStatusDot.ForeColor = Color.Red;
                lblStatusValue.Text = "故障";
                lblStatusValue.ForeColor = Color.Red;
                lblFault.Text = $"故障: {_device.FaultInfo}";
                toolTip.SetToolTip(lblFault, _device.FaultInfo);
                lnkToggle.Text = "禁用";
                // 故障：快速闪烁 (300ms)
                enableBlink = true;
                blinkInterval = 300;
                //
                AnnounceFault(_device);
            }
            else if (_device.Status == "工作中") // 对应图例蓝色
            {
                lblStatusDot.ForeColor = Color.DodgerBlue;
                // 如果有正在打印的任务，显示出来
                if (!string.IsNullOrEmpty(_device.CurrentTaskInfo))
                    lblStatusValue.Text = $"工作中 ({_device.CurrentTaskInfo})";
                else
                    lblStatusValue.Text = "工作中";

                lblStatusValue.ForeColor = Color.DodgerBlue;
                lblFault.Text = "";
                lnkToggle.Text = "禁用";
                enableBlink = true;
                blinkInterval = 800;
            }
            else // 默认为闲置 (绿色)
            {
                lblStatusDot.ForeColor = Color.LimeGreen;
                lblStatusValue.Text = "闲置"; // 也就是正常/空闲
                lblStatusValue.ForeColor = Color.Green;
                lblFault.Text = "";
                lnkToggle.Text = "禁用";

                // 工作中：慢速呼吸闪烁 (800ms)
                enableBlink = true;
                blinkInterval = 800;
            }

            // 应用闪烁逻辑
            if (enableBlink)
            {
                _blinkTimer.Interval = blinkInterval;
                if (!_blinkTimer.Enabled) _blinkTimer.Start();
                _targetColor = lblStatusDot.ForeColor;
            }
            else
            {
                _blinkTimer.Stop();
                // 停止时确保颜色回归为目标色，而不是灰白色
                lblStatusDot.ForeColor = _targetColor;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            ControlPaint.DrawBorder(e.Graphics, this.ClientRectangle, Color.LightGray, ButtonBorderStyle.Solid);
        }

        /// <summary>
        /// 语音播报方法
        /// </summary>
        /// <param name="device"></param>
        private void AnnounceFault(PrinterDevice device)
        {
            if (_speechSynthesizer != null)
            {
                string text = $"{device.DisplayName},故障， 故障信息 {device.FaultInfo ?? "未知错误"}，请查看";

                _speechSynthesizer.SpeakAsync(text);
                Logger.Info($"执行语音播报,{text}");
            }
        }
    }
}
