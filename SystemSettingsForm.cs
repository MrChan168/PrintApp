using PrintApp.Services;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PrintApp
{
    /// <summary>
    /// 系统设置窗体
    /// 功能：统一管理订单轮询、打印机监控等全局配置
    /// </summary>
    public class SystemSettingsForm : Form
    {
        private TabControl _tabControl;
        private NumericUpDown _numPollingInterval;
        private CheckedListBox _clbErrors;
        private Button _btnSave;
        private Button _btnCancel;

        // WMI DetectedErrorState 标准代码字典
        private readonly Dictionary<int, string> _wmiErrorMap = new Dictionary<int, string>
        {
            { 0, "状态未知 (Unknown)" },
            { 1, "其他错误 (Other)" },
            { 3, "纸张不足 (Low Paper)" },
            { 4, "缺纸 (No Paper)" },
            { 5, "墨粉/墨水不足 (Low Toner)" },
            { 6, "无墨粉/墨水 (No Toner)" },
            { 7, "门/盖打开 (Door Open)" },
            { 8, "卡纸 (Jammed)" },
            { 9, "设备离线 (Offline)" },
            { 10, "需服务/维修 (Service Requested)" },
            { 11, "出纸盘满 (Output Bin Full)" }
        };

        public SystemSettingsForm()
        {
            this.Text = "系统参数设置";
            this.Size = new Size(450, 550);
            this.StartPosition = FormStartPosition.CenterParent;
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.MinimizeBox = false;

            InitializeUI();
            LoadConfig();
        }

        private void InitializeUI()
        {
            _tabControl = new TabControl
            {
                Dock = DockStyle.Top,
                Height = 440,
                Padding = new Point(10, 6)
            };

            // --- Tab 1: 常规设置 (订单轮询) ---
            TabPage tabGeneral = new TabPage("常规设置");
            tabGeneral.Padding = new Padding(20);
            tabGeneral.BackColor = Color.White;

            Label lblPoll = new Label
            {
                Text = "订单自动轮询间隔 (秒):",
                Location = new Point(20, 30),
                AutoSize = true,
                Font = new Font("微软雅黑", 10)
            };

            _numPollingInterval = new NumericUpDown
            {
                Location = new Point(20, 60),
                Width = 120,
                Minimum = 1,
                Maximum = 3600,
                Value = 5, // 默认值
                Font = new Font("微软雅黑", 10)
            };

            Label lblTip = new Label
            {
                Text = "说明：设置程序自动从云端拉取新订单的时间间隔。\n\n建议值：3 ~ 10 秒。\n\n设置过短可能占用较多网络资源。",
                Location = new Point(20, 100),
                Size = new Size(350, 60),
                ForeColor = Color.Gray
            };

            tabGeneral.Controls.Add(lblPoll);
            tabGeneral.Controls.Add(_numPollingInterval);
            tabGeneral.Controls.Add(lblTip);

            // --- Tab 2: 监控设置 (WMI 过滤) ---
            TabPage tabMonitor = new TabPage("打印机监控");
            tabMonitor.Padding = new Padding(10);
            tabMonitor.BackColor = Color.White;

            Label lblMonitorDesc = new Label
            {
                Text = "勾选希望【忽略】的警告状态（显示为就绪）：",
                Dock = DockStyle.Top,
                Height = 30,
                Font = new Font("微软雅黑", 9),
                ForeColor = Color.DimGray
            };

            _clbErrors = new CheckedListBox
            {
                Dock = DockStyle.Fill,
                CheckOnClick = true,
                Font = new Font("微软雅黑", 10),
                BorderStyle = BorderStyle.FixedSingle
            };
            // 填充错误列表
            foreach (var kvp in _wmiErrorMap)
            {
                _clbErrors.Items.Add(new WmiErrorItem { Code = kvp.Key, Name = kvp.Value });
            }

            tabMonitor.Controls.Add(_clbErrors);
            tabMonitor.Controls.Add(lblMonitorDesc);

            // --- 添加 Tabs ---
            _tabControl.TabPages.Add(tabGeneral);
            _tabControl.TabPages.Add(tabMonitor);

            // --- 底部按钮 ---
            Panel pnlBottom = new Panel { Dock = DockStyle.Bottom, Height = 60, BackColor = SystemColors.Control };
            _btnSave = new Button
            {
                Text = "保存生效",
                DialogResult = DialogResult.OK,
                Location = new Point(110, 12),
                Size = new Size(100, 36),
                BackColor = Color.DodgerBlue,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand
            };
            _btnSave.Click += BtnSave_Click;

            _btnCancel = new Button
            {
                Text = "取消",
                DialogResult = DialogResult.Cancel,
                Location = new Point(230, 12),
                Size = new Size(100, 36),
                Cursor = Cursors.Hand
            };

            pnlBottom.Controls.Add(_btnSave);
            pnlBottom.Controls.Add(_btnCancel);

            this.Controls.Add(_tabControl);
            this.Controls.Add(pnlBottom);
        }

        private void LoadConfig()
        {
            string configPath = Path.Combine(Application.StartupPath, "config.ini");
            if (!File.Exists(configPath)) return;

            try
            {
                string[] lines = File.ReadAllLines(configPath);

                // 1. 读取轮询间隔
                var pollLine = lines.FirstOrDefault(l => l.StartsWith("PollingInterval="));
                if (pollLine != null && int.TryParse(pollLine.Substring("PollingInterval=".Length), out int interval))
                {
                    if (interval >= _numPollingInterval.Minimum && interval <= _numPollingInterval.Maximum)
                    {
                        _numPollingInterval.Value = interval;
                    }
                }

                // 2. 读取忽略的 WMI 错误码
                var wmiLine = lines.FirstOrDefault(l => l.StartsWith("IgnoredWmiCodes="));
                HashSet<int> ignoredIds = new HashSet<int>();

                // 优先从内存读取当前生效的，如果内存没初始化，再从文件读
                if (LocalPrinterMonitor.IgnoredErrorCodes != null && LocalPrinterMonitor.IgnoredErrorCodes.Count > 0)
                {
                    ignoredIds = LocalPrinterMonitor.IgnoredErrorCodes;
                }
                else if (wmiLine != null)
                {
                    string val = wmiLine.Substring("IgnoredWmiCodes=".Length);
                    var ids = val.Split(new char[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                    foreach (var id in ids)
                    {
                        if (int.TryParse(id, out int code)) ignoredIds.Add(code);
                    }
                }

                // 勾选列表
                for (int i = 0; i < _clbErrors.Items.Count; i++)
                {
                    var item = _clbErrors.Items[i] as WmiErrorItem;
                    if (ignoredIds.Contains(item.Code))
                    {
                        _clbErrors.SetItemChecked(i, true);
                    }
                }
            }
            catch { }
        }

        private void BtnSave_Click(object sender, EventArgs e)
        {
            // 1. 收集数据
            int pollingInterval = (int)_numPollingInterval.Value;

            List<string> selectedIds = new List<string>();
            HashSet<int> newIgnoredSet = new HashSet<int>();
            foreach (var item in _clbErrors.CheckedItems)
            {
                if (item is WmiErrorItem errorItem)
                {
                    selectedIds.Add(errorItem.Code.ToString());
                    newIgnoredSet.Add(errorItem.Code);
                }
            }

            // 2. 立即更新静态变量 (让 LocalPrinterMonitor 立即生效)
            LocalPrinterMonitor.IgnoredErrorCodes = newIgnoredSet;

            // 3. 保存到 config.ini
            SaveToConfigFile(pollingInterval, string.Join(",", selectedIds));

            this.Close();
        }

        private void SaveToConfigFile(int interval, string ignoredCodes)
        {
            try
            {
                string configPath = Path.Combine(Application.StartupPath, "config.ini");
                List<string> lines = new List<string>();
                if (File.Exists(configPath))
                {
                    lines = File.ReadAllLines(configPath).ToList();
                }

                // 更新 PollingInterval
                UpdateOrAdd(lines, "PollingInterval", interval.ToString());

                // 更新 IgnoredWmiCodes
                UpdateOrAdd(lines, "IgnoredWmiCodes", ignoredCodes);

                File.WriteAllLines(configPath, lines);

                MessageBox.Show("设置已保存！\n部分设置（如轮询间隔）可能需要重启软件或在主界面重新加载才能完全生效。", "成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"保存配置文件失败: {ex.Message}", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void UpdateOrAdd(List<string> lines, string key, string value)
        {
            int index = lines.FindIndex(l => l.Trim().StartsWith(key + "="));
            if (index != -1) lines[index] = $"{key}={value}";
            else lines.Add($"{key}={value}");
        }

        private class WmiErrorItem
        {
            public int Code { get; set; }
            public string Name { get; set; }
            public override string ToString() => Name;
        }
    }
}
