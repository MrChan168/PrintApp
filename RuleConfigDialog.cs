using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PrintApp
{
    /// <summary>
    /// 矩阵式规则配置弹窗 
    /// </summary>
    public class RuleConfigDialog : Form
    {
        public string ResultRules { get; private set; }
        private DataGridView dgvMatrix;

        public RuleConfigDialog(string currentRules)
        {
            this.Text = "配置打印设备分单规则";
            this.Size = new Size(600, 450);
            this.StartPosition = FormStartPosition.CenterParent;
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.BackColor = Color.White;

            Label lblTitle = new Label { Text = "勾选该打印机支持的“纸张+色彩+单双面”组合：", AutoSize = true, Location = new Point(20, 20), Font = new Font("微软雅黑", 10, FontStyle.Bold) };
            this.Controls.Add(lblTitle);

            // 初始化矩阵表格
            dgvMatrix = new DataGridView
            {
                Location = new Point(20, 50),
                Size = new Size(540, 300),
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                RowHeadersVisible = false,
                BackgroundColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle,
                ColumnHeadersHeight = 35,
                RowTemplate = { Height = 35 }
            };
            // 添加列
            dgvMatrix.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "纸张规格", ReadOnly = true, Width = 100 });
            dgvMatrix.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "黑白-单面", Width = 100 });
            dgvMatrix.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "黑白-双面", Width = 100 });
            dgvMatrix.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "彩色-单面", Width = 100 });
            dgvMatrix.Columns.Add(new DataGridViewCheckBoxColumn { HeaderText = "彩色-双面", Width = 100 });

            // 添加行数据
            string[] papers = { "A4", "A3", "B5", "8K", "16K" };
            foreach (var p in papers)
            {
                dgvMatrix.Rows.Add(p, false, false, false, false);
            }

            // 回显已保存的规则
            // 规则格式示例: "A4:黑白:单面;A3:彩色:双面"
            if (!string.IsNullOrEmpty(currentRules))
            {
                var rules = currentRules.Split(';');
                foreach (var rule in rules)
                {
                    var parts = rule.Split(':'); // [0]=A4, [1]=黑白, [2]=单面
                    if (parts.Length >= 2)
                    {
                        string paper = parts[0];
                        string color = parts[1];
                        // 兼容旧数据的两段式 "A4:黑白"，默认为单面
                        string side = parts.Length > 2 ? parts[2] : "单面";

                        foreach (DataGridViewRow row in dgvMatrix.Rows)
                        {
                            if (row.Cells[0].Value.ToString() == paper)
                            {
                                int colIndex = -1;
                                if (color == "黑白" && side == "单面") colIndex = 1;
                                else if (color == "黑白" && side == "双面") colIndex = 2;
                                else if (color == "彩色" && side == "单面") colIndex = 3;
                                else if (color == "彩色" && side == "双面") colIndex = 4;

                                if (colIndex > 0) row.Cells[colIndex].Value = true;
                            }
                        }
                    }
                }
            }
            this.Controls.Add(dgvMatrix);

            // 底部按钮
            Button btnOk = new Button { Text = "确定保存", DialogResult = DialogResult.OK, Location = new Point(200, 360), Size = new Size(100, 35), BackColor = Color.FromArgb(22, 155, 213), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
            Button btnCancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel, Location = new Point(320, 360), Size = new Size(100, 35), BackColor = Color.WhiteSmoke, ForeColor = Color.Black, FlatStyle = FlatStyle.Flat };

            btnOk.Click += BtnOk_Click;

            this.Controls.Add(btnOk);
            this.Controls.Add(btnCancel);
        }

        private void BtnOk_Click(object sender, EventArgs e)
        {
            // 收集勾选的规则
            List<string> rules = new List<string>();

            foreach (DataGridViewRow row in dgvMatrix.Rows)
            {
                string paper = row.Cells[0].Value.ToString();

                if (Convert.ToBoolean(row.Cells[1].Value)) rules.Add($"{paper}:黑白:单面");
                if (Convert.ToBoolean(row.Cells[2].Value)) rules.Add($"{paper}:黑白:双面");
                if (Convert.ToBoolean(row.Cells[3].Value)) rules.Add($"{paper}:彩色:单面");
                if (Convert.ToBoolean(row.Cells[4].Value)) rules.Add($"{paper}:彩色:双面");
            }

            ResultRules = string.Join(";", rules);
        }

    }
}
