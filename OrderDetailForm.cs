using Newtonsoft.Json;
using PrintApp.Model;
using SmartProduction.Core.Models.Order;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PrintApp
{
    /// <summary>
    /// 订单详情窗体
    /// 功能：展示特定订单包含的所有文件明细列表
    /// </summary>
    public partial class OrderDetailForm : Form
    {
        private Label lblOrderId;
        private DataGridView dgvFiles;
        private Button btnClose;

        /// <summary>
        /// 构造函数
        /// </summary>
        /// <param name="order">需要展示的订单对象</param>
        public OrderDetailForm(PrintOrder order)
        {
            this.Text = "订单详情";
            this.Size = new Size(1200, 600);
            this.StartPosition = FormStartPosition.CenterParent;
            this.BackColor = Color.WhiteSmoke;
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;

            InitializeUI();
            LoadData(order);
        }

        private void InitializeUI()
        {
            // 1. 顶部标题区域
            Panel pnlHeader = new Panel { Dock = DockStyle.Top, Height = 80, BackColor = Color.White, Padding = new Padding(20) };
            Label lblTitle = new Label { Text = "订单文件列表", Font = new Font("微软雅黑", 14, FontStyle.Bold), AutoSize = true, Location = new Point(20, 15) };

            // 友好提示标签
            Label lblHint = new Label
            {
                Text = "💡 小提示：鼠标悬停在表格的【文档张数】或【打印份数】上，可查看组合任务的详细构成。",
                Font = new Font("微软雅黑", 9),
                ForeColor = Color.FromArgb(100, 100, 100), // 灰色字
                AutoSize = true,
                Location = new Point(180, 22) // 放在标题右侧
            };

            // 灰色分割线
            Label lblLine = new Label { BorderStyle = BorderStyle.Fixed3D, Height = 2, Width = 840, Location = new Point(20, 50), Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };

            lblOrderId = new Label { Text = "订单编号：--", Font = new Font("微软雅黑", 10), AutoSize = true, Location = new Point(20, 60), ForeColor = Color.Gray };

            pnlHeader.Controls.AddRange(new Control[] { lblTitle,lblHint, lblLine, lblOrderId });
            this.Controls.Add(pnlHeader);

            // 2. 底部按钮区域
            Panel pnlBottom = new Panel { Dock = DockStyle.Bottom, Height = 60, BackColor = Color.WhiteSmoke };
            btnClose = new Button
            {
                Text = "关闭",
                Size = new Size(120, 35),
                Location = new Point((this.Width - 140) / 2, 10),
                BackColor = Color.FromArgb(22, 155, 213),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat
            };
            btnClose.Click += (s, e) => this.Close();
            pnlBottom.Controls.Add(btnClose);
            this.Controls.Add(pnlBottom);

            // 3. 中间表格区域
            dgvFiles = new DataGridView
            {
                Dock = DockStyle.Fill,
                BackgroundColor = Color.White,
                AutoGenerateColumns = false,
                AllowUserToAddRows = false,
                RowHeadersVisible = false,
                ColumnHeadersHeight = 35,
                RowTemplate = { Height = 30 },
                ShowCellToolTips = true, // 开启自带的Tooltip功能
                ReadOnly = true
            };

            // 表头样式
            dgvFiles.ColumnHeadersDefaultCellStyle.BackColor = Color.White;
            dgvFiles.ColumnHeadersDefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            dgvFiles.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;

            // 列配置 (完全对应截图)
            dgvFiles.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "序号", DataPropertyName = "Index", Width = 40 });
            dgvFiles.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "文件名称", DataPropertyName = "FileName", Width = 200 });
            dgvFiles.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "班级名", DataPropertyName = "ClassName", Width = 80 });
            dgvFiles.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "文档张数", DataPropertyName = "PaperNum", Name = "colPaperNum", Width = 80 });
            dgvFiles.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "打印份数", DataPropertyName = "PrintNum", Name = "colPrintNum", Width = 80 });
            //dgvFiles.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "打印要求", DataPropertyName = "PrintingRequirements", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
            var colReq = new DataGridViewTextBoxColumn
            {
                HeaderText = "打印要求",
                DataPropertyName = "PrintingRequirements",
                AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
                MinimumWidth = 120
            };
            colReq.DefaultCellStyle.WrapMode = DataGridViewTriState.True; // 允许内容换行
            colReq.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter; // 左对齐更易读
            dgvFiles.Columns.Add(colReq);
            dgvFiles.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "打印状态", DataPropertyName = "PrintStatusStr", Width = 100 });
            dgvFiles.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "实际打印张数", DataPropertyName = "HistoryActualPages", Width = 120 });
            dgvFiles.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "异常信息", DataPropertyName = "ErrorMessage", Name = "colErrorMessage", Width = 150 });

            // 绑定事件处理
            dgvFiles.CellFormatting += DgvFiles_CellFormatting;
            dgvFiles.CellToolTipTextNeeded += DgvFiles_CellToolTipTextNeeded;
            // 容器 Panel 用于设置边距
            Panel pnlGridContainer = new Panel { Dock = DockStyle.Fill, Padding = new Padding(20) };
            pnlGridContainer.Controls.Add(dgvFiles);
            this.Controls.Add(pnlGridContainer);
            pnlGridContainer.BringToFront();
        }

        /// <summary>
        /// 格式化单元格显示
        /// </summary>
        private void DgvFiles_CellFormatting(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.ColumnIndex < 0 || e.RowIndex < 0) return;

            string colName = dgvFiles.Columns[e.ColumnIndex].Name;
            // 处理“失败原因”列：如果有内容，显示红色
            if (colName == "colErrorMessage")
            {
                if (e.Value != null && !string.IsNullOrEmpty(e.Value.ToString()))
                {
                    e.CellStyle.ForeColor = Color.Red; // 失败原因用红色显示更醒目
                }
            }
        }

        /// <summary>
        /// 单元格提示事件：鼠标悬停显示完整内容
        /// </summary>
        private void DgvFiles_CellToolTipTextNeeded(object sender, DataGridViewCellToolTipTextNeededEventArgs e)
        {
            if (e.RowIndex >= 0 && e.ColumnIndex >= 0)
            {
                // 获取当前列名
                string colName = dgvFiles.Columns[e.ColumnIndex].Name;
                var file = dgvFiles.Rows[e.RowIndex].DataBoundItem as OrderFileDetail;

                // 如果是“失败原因”列，且内容不为空，强制设置ToolTip为单元格内容
                if (colName == "colErrorMessage")
                {
                    var cellValue = dgvFiles.Rows[e.RowIndex].Cells[e.ColumnIndex].Value;
                    if (cellValue != null && !string.IsNullOrEmpty(cellValue.ToString()))
                    {
                        e.ToolTipText = cellValue.ToString();
                    }
                }

                // 为了方便用户，如果下载状态显示“下载失败”，鼠标放上去也可以显示原因
                if (colName == "colDownloadStatus")
                {
                    // var file = dgvFiles.Rows[e.RowIndex].DataBoundItem as dynamic;
                    if (file != null && file.DownloadStatus == 1 && !string.IsNullOrEmpty(file.ErrorMessage))
                    {
                        e.ToolTipText = $"失败原因: {file.ErrorMessage}";
                    }
                }


                // 鼠标悬停在页数或份数上时，显示详细的任务构成
                if ((colName == "colPaperNum" || colName == "colPrintNum") && file != null && file.TaskDetails != null)
                {
                    try
                    {

                        if (file.TaskDetails.Any())
                        {
                            StringBuilder sb = new StringBuilder();
                            sb.AppendLine("📋 组合文件任务详情：");
                            foreach (var d in file.TaskDetails)
                            {
                                string typeName = GetTaskTypeName(d.Type);
                                sb.AppendLine($" - {typeName}: {d.DocumentPages}页 × {d.PrintNum}份");
                            }
                            e.ToolTipText = sb.ToString();
                        }
                    }
                    catch { }
                }

            }
        }

        // 辅助方法：将 Type 转换为中文名称
        private string GetTaskTypeName(int type)
        {
            switch (type)
            {
                case 1: return "作业/试卷";
                case 2: return "答案";
                case 3: return "讲义/解析";
                case 4: return "答题卡";
                case 5: return "题目";
                default: return "未知类型";
            }
        }

        private void LoadData(PrintOrder order)
        {
            if (order != null)
            {
                lblOrderId.Text = $"订单编号：{order.OrderId}";
                dgvFiles.DataSource = order.Files;
            }
        }
    }
}
