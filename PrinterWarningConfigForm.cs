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
    /// 打印机状态忽略配置窗体
    /// </summary>
    public class PrinterWarningConfigForm : Form
    {
        private CheckedListBox _clbErrors;
        private Button _btnSave;
        private Button _btnCancel;
        private CheckBox _chkIgnoreUnknown;

        // WMI DetectedErrorState 标准代码字典
        private readonly Dictionary<int, string> _wmiErrorMap = new Dictionary<int, string>
        {
            { 0, "状态未知 (Unknown)" },
            { 1, "其他错误 (Other)" },
            // { 2, "无错误" }, // 正常状态不用列出来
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

        public PrinterWarningConfigForm()
        {
            this.Text = "打印机警告过滤设置";
            this.Size = new Size(400, 500);
            this.StartPosition = FormStartPosition.CenterParent;
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.MinimizeBox = false;

            InitializeUI();
            LoadConfig();
        }

        private void InitializeUI()
        {
            Label lblDesc = new Label
            {
                Text = "请勾选您希望【忽略】的警告状态。\n被勾选的状态将显示为“就绪”，而不是“警告/故障”。",
                Dock = DockStyle.Top,
                Height = 60,
                Padding = new Padding(10),
                Font = new Font("微软雅黑", 9),
                ForeColor = Color.Gray
            };

            _clbErrors = new CheckedListBox
            {
                Dock = DockStyle.Fill,
                CheckOnClick = true, // 点击即勾选
                Font = new Font("微软雅黑", 10)
            };

            // 填充列表
            foreach (var kvp in _wmiErrorMap)
            {
                _clbErrors.Items.Add(new WmiErrorItem { Code = kvp.Key, Name = kvp.Value });
            }

            // 底部按钮区域
            Panel pnlBottom = new Panel { Dock = DockStyle.Bottom, Height = 60 };

            _btnSave = new Button
            {
                Text = "保存设置",
                DialogResult = DialogResult.OK,
                Location = new Point(80, 15),
                Size = new Size(100, 35),
                BackColor = Color.DodgerBlue,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            _btnSave.Click += BtnSave_Click;

            _btnCancel = new Button
            {
                Text = "取消",
                DialogResult = DialogResult.Cancel,
                Location = new Point(200, 15),
                Size = new Size(100, 35)
            };

            pnlBottom.Controls.Add(_btnSave);
            pnlBottom.Controls.Add(_btnCancel);

            this.Controls.Add(_clbErrors);
            this.Controls.Add(lblDesc);
            this.Controls.Add(pnlBottom);
        }

        private void LoadConfig()
        {
            // 1. 读取当前已忽略的 ID 列表
            HashSet<int> ignoredIds = LocalPrinterMonitor.IgnoredErrorCodes ?? new HashSet<int>();

            // 2. 勾选列表
            for (int i = 0; i < _clbErrors.Items.Count; i++)
            {
                var item = _clbErrors.Items[i] as WmiErrorItem;
                if (ignoredIds.Contains(item.Code))
                {
                    _clbErrors.SetItemChecked(i, true);
                }
            }
        }

        private void BtnSave_Click(object sender, EventArgs e)
        {
            // 1. 收集勾选的 ID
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

            // 2. 更新内存中的配置 (立即生效)
            LocalPrinterMonitor.IgnoredErrorCodes = newIgnoredSet;

            // 3. 保存到 config.ini
            SaveToConfigFile(string.Join(",", selectedIds));

            this.Close();
        }

        private void SaveToConfigFile(string value)
        {
            try
            {
                string configPath = Path.Combine(Application.StartupPath, "config.ini");
                List<string> lines = new List<string>();
                if (File.Exists(configPath))
                {
                    lines = File.ReadAllLines(configPath).ToList();
                }

                // 查找并更新 IgnoredWmiCodes
                int index = lines.FindIndex(l => l.Trim().StartsWith("IgnoredWmiCodes="));
                string newLine = $"IgnoredWmiCodes={value}";

                if (index != -1) lines[index] = newLine;
                else lines.Add(newLine);

                File.WriteAllLines(configPath, lines);
                MessageBox.Show("设置已保存，监控状态将即时更新。", "成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"保存配置文件失败: {ex.Message}", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        // 辅助类：用于 ListBox 显示
        private class WmiErrorItem
        {
            public int Code { get; set; }
            public string Name { get; set; }
            public override string ToString() => Name; // ListBox 显示这个文本
        }
    }
}
