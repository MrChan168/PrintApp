using Newtonsoft.Json;
using PrintApp.Model;
using PrintApp.Services;
using PrintApp.Utils;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Drawing.Printing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PrintApp
{
    /// <summary>
    /// 设备管理窗体
    /// 功能：区分“已添加”和“未添加”两个Tab，支持表格内编辑配置、添加、解绑
    /// </summary>
    public partial class DeviceSetupForm : Form
    {
        private ApiService _apiService; // 注入服务
        // 数据源引用
        public List<PrinterDevice> ManagedDevices { get; private set; }
        private List<PrinterDevice> _unmanagedDevices; // 临时存储未添加的设备

        // 保存回调委托，用于通知上层保存数据
        private Action _saveCallback;

        private BindingSource _bsAdded;
        private BindingSource _bsUnadded;

        // UI 控件
        private Panel pnlNavBar;       // 顶部导航容器
        private Button btnTabAdded;    // Tab: 已添加
        private Button btnTabUnadded;  // Tab: 未添加
        private Panel pnlNavIndicator; // 导航指示条
        private DataGridView dgvAdded;   // 表格: 已添加
        private DataGridView dgvUnadded; // 表格: 未添加
        private Panel pnlBottom;         // 底部容器
        private Label lblTip;            // 底部提示
        private Button btnReload;        // 刷新按钮

        // --- 布局容器 ---
        private Panel pnlGridContainer;

        // 用于模拟多选下拉框的浮动控件
        private CheckedListBox _clbPaperMultiSelect;
        private Popup _popupPaperHelper;
        // 用于记录当前正在编辑的表格和行
        private Tuple<DataGridView, int> _editingContext;

        //颜色单选 Popup
        private ListBox _lbColorSingleSelect;
        private Popup _popupColorHelper;

        // --- 配色常量 (与主界面保持一致) ---
        private readonly Color COLOR_PRIMARY = Color.FromArgb(22, 155, 213);
        private readonly Color COLOR_BG = Color.WhiteSmoke;
        private readonly Color COLOR_GRID_HEADER = Color.FromArgb(245, 247, 250);
        private readonly Color COLOR_TEXT_GRAY = Color.FromArgb(100, 100, 100);
        // 按钮基础颜色
        private readonly Color COLOR_BTN_SAVE = Color.FromArgb(22, 155, 213); // 蓝色保存
        private readonly Color COLOR_BTN_DELETE = Color.FromArgb(255, 85, 85); // 红色解绑
        private readonly Color COLOR_BTN_ADD = Color.FromArgb(40, 167, 69);   // 绿色添加
        private readonly Color COLOR_BTN_CONFIG = Color.FromArgb(255, 193, 7); // 黄色配置按钮
        // 选中行的淡蓝色背景 (与 MainForm 保持一致)
        private readonly Color COLOR_SELECTION_BG = Color.FromArgb(235, 245, 255);

        // 鼠标交互状态追踪变量
        private int _hotRowIndex = -1;
        private int _hotColumnIndex = -1;
        private bool _isMouseDown = false;

        /// <summary>
        /// 构造函数
        /// </summary>
        /// <param name="currentManaged">当前主程序中的设备列表引用</param>
        public DeviceSetupForm(List<PrinterDevice> currentManaged, Action saveCallback)
        {
            this.Text = "管理设备";
            this.Size = new Size(1400, 650);
            this.StartPosition = FormStartPosition.CenterParent;
            this.BackColor = Color.White; // 全白底色更干净

            ManagedDevices = currentManaged;
            _saveCallback = saveCallback;//保存委托
            _unmanagedDevices = new List<PrinterDevice>();
            _apiService = new ApiService();

            _bsAdded = new BindingSource();
            _bsAdded.DataSource = ManagedDevices; // 初始绑定

            _bsUnadded = new BindingSource();
            _bsUnadded.DataSource = _unmanagedDevices;

            InitializeUI();
            LoadSystemPrinters();
            SwitchTab(true);

        }

        private void InitializeUI()
        {
            // 初始化【纸张多选】Popup
            //_clbPaperMultiSelect = new CheckedListBox { CheckOnClick = true, BorderStyle = BorderStyle.FixedSingle };_clbPaperMultiSelect.Items.AddRange(new object[] { "A4", "A3", "B5", "8K", "16K" });
            _clbPaperMultiSelect = new CheckedListBox();

            // 1. 基础属性配置
            _clbPaperMultiSelect.BorderStyle = BorderStyle.None; // 建议外层套个Panel加边框
            _clbPaperMultiSelect.Width = 140;
            _clbPaperMultiSelect.Height = 220;
            _clbPaperMultiSelect.BackColor = Color.White;

            // 2. 启用自绘 (关键)
            // 对于 CheckedListBox，开启此模式后，系统就不会画那个默认的丑框了，由我们全权负责
            _clbPaperMultiSelect.DrawMode = DrawMode.OwnerDrawFixed;
            _clbPaperMultiSelect.ItemHeight = 40; // 舒适的行高
            _clbPaperMultiSelect.IntegralHeight = false;
            _clbPaperMultiSelect.Font = new Font("微软雅黑", 10.5F, FontStyle.Regular);
            _clbPaperMultiSelect.Cursor = Cursors.Hand;

            // 3. 交互模式 (CheckedListBox 特有属性)
            // CheckOnClick = true 是关键，让用户点整行任何位置都能勾选，不用非得点小框
            _clbPaperMultiSelect.CheckOnClick = true;
            _clbPaperMultiSelect.SelectionMode = SelectionMode.One; // 保持单选高亮即可，勾选状态是独立的

            // 4. 添加数据
            if (_clbPaperMultiSelect.Items.Count == 0)
            {
                _clbPaperMultiSelect.Items.AddRange(new object[] { "A4", "A3", "B5", "8K", "16K" });
            }

            // 5. [核心] 绘制事件
            _clbPaperMultiSelect.DrawItem -= OnPaperListDrawItem;
            _clbPaperMultiSelect.DrawItem += OnPaperListDrawItem;

            void OnPaperListDrawItem(object sender, DrawItemEventArgs e)
            {
                if (e.Index < 0) return;

                // 强制转换为 CheckedListBox
                var clb = (CheckedListBox)sender;
                var g = e.Graphics;
                string text = clb.Items[e.Index].ToString();

                // [关键差异] CheckedListBox 判断是否勾选必须用 GetItemChecked
                bool isChecked = clb.GetItemChecked(e.Index);

                // 判断鼠标是否悬停/选中该行 (视觉上的高亮)
                bool isHover = (e.State & DrawItemState.Selected) == DrawItemState.Selected;

                // 配色定义
                Color backColor = isHover ? Color.FromArgb(240, 248, 255) : Color.White; // 悬停淡蓝
                Color checkColor = Color.FromArgb(0, 102, 204); // 品牌蓝
                Color borderColor = isChecked ? checkColor : Color.FromArgb(180, 180, 180); // 未勾选时灰色

                // A. 填充行背景
                using (var brush = new SolidBrush(backColor))
                    g.FillRectangle(brush, e.Bounds);

                // B. 绘制自定义复选框 (完全手绘，替代系统自带的)
                int boxSize = 16;
                int boxX = e.Bounds.X + 12; // 左边距
                int boxY = e.Bounds.Y + (e.Bounds.Height - boxSize) / 2; // 垂直居中
                Rectangle boxRect = new Rectangle(boxX, boxY, boxSize, boxSize);

                // 开启抗锯齿，让方框和对勾更平滑
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

                if (isChecked)
                {
                    // 勾选状态：实心蓝底 + 白勾
                    using (var brush = new SolidBrush(checkColor))
                        g.FillRectangle(brush, boxRect);

                    using (var pen = new Pen(Color.White, 2f))
                    {
                        // 手绘对勾坐标
                        Point p1 = new Point(boxX + 3, boxY + 7);
                        Point p2 = new Point(boxX + 6, boxY + 11);
                        Point p3 = new Point(boxX + 13, boxY + 4);
                        g.DrawLines(pen, new Point[] { p1, p2, p3 });
                    }
                }
                else
                {
                    // 未勾选状态：灰色边框空心
                    using (var pen = new Pen(borderColor, 1.5f))
                        g.DrawRectangle(pen, boxRect);
                }

                // C. 绘制文字
                Color textColor = isChecked ? checkColor : Color.FromArgb(64, 64, 64);
                // 文字位置要避开左边的复选框
                Rectangle textRect = new Rectangle(boxX + boxSize + 12, e.Bounds.Y, e.Bounds.Width - 40, e.Bounds.Height);

                using (var brush = new SolidBrush(textColor))
                {
                    g.DrawString(text, clb.Font, brush, textRect, new StringFormat
                    {
                        LineAlignment = StringAlignment.Center, // 垂直居中
                        Alignment = StringAlignment.Near        // 左对齐
                    });
                }

                // 去掉系统自带的焦点虚线框
                // e.DrawFocusRectangle();
            }
            ;
            _popupPaperHelper = new Popup(_clbPaperMultiSelect);
            _popupPaperHelper.Closed += _popupPaperHelper_Closed;

            // 初始化【颜色单选】Popup
            _lbColorSingleSelect = new ListBox
            {
                // 1. 基础样式优化
                BorderStyle = BorderStyle.None, // 去掉老土的凹陷边框
                Width = 140,                    // 稍微宽一点，大气
                Height = 80,                    // 2行 * 40px
                BackColor = Color.White,

                // 2. 启用自绘模式 (关键)
                DrawMode = DrawMode.OwnerDrawFixed,
                ItemHeight = 40,                // 设置舒适的行高 (原来默认只有12-15)
                IntegralHeight = true,          // 确保不会只显示半行

                // 3. 字体优化
                Font = new Font("微软雅黑", 10.5F, FontStyle.Regular),
                Cursor = Cursors.Hand           // 鼠标放上去变小手
            };
            _lbColorSingleSelect.Items.AddRange(new object[] { "黑白", "彩色" });

            // 4. 核心：重写绘制事件 (让它变好看的魔法)
            _lbColorSingleSelect.DrawItem += (sender, e) =>
            {
                if (e.Index < 0) return;
                var listBox = (ListBox)sender;
                var text = listBox.Items[e.Index].ToString();
                var g = e.Graphics;

                // --------------------------------------------------
                // A. 状态判断
                // --------------------------------------------------
                bool isSelected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;

                // 定义配色 (仿现代 Web 风格)
                Color backColor = isSelected ? Color.FromArgb(235, 245, 255) : Color.White; // 选中：浅蓝背景
                Color textColor = isSelected ? Color.FromArgb(0, 102, 204) : Color.FromArgb(64, 64, 64); // 选中：深蓝字

                // --------------------------------------------------
                // B. 绘制背景
                // --------------------------------------------------
                using (var brush = new SolidBrush(backColor))
                {
                    g.FillRectangle(brush, e.Bounds);
                }

                // --------------------------------------------------
                // C. 绘制装饰图标 (产品感的来源)
                // --------------------------------------------------
                // 在文字左边画一个小方块示意图
                int iconSize = 14;
                int iconX = e.Bounds.X + 15;
                int iconY = e.Bounds.Y + (e.Bounds.Height - iconSize) / 2;
                Rectangle iconRect = new Rectangle(iconX, iconY, iconSize, iconSize);

                if (text == "黑白")
                {
                    // 画一个黑灰渐变或纯色的方块
                    using (var brush = new SolidBrush(Color.FromArgb(80, 80, 80)))
                    {
                        g.FillRectangle(brush, iconRect); // 灰色方块代表黑白
                    }
                }
                else // "彩色"
                {
                    // 画一个四色方块 (CMYK 感觉)
                    int half = iconSize / 2;
                    g.FillRectangle(Brushes.Cyan, iconX, iconY, half, half);          // 左上蓝
                    g.FillRectangle(Brushes.Magenta, iconX + half, iconY, half, half); // 右上红
                    g.FillRectangle(Brushes.Yellow, iconX, iconY + half, half, half);  // 左下黄
                    g.FillRectangle(Brushes.Black, iconX + half, iconY + half, half, half); // 右下黑
                }

                // --------------------------------------------------
                // D. 绘制文字
                // --------------------------------------------------
                // 文字位置向右偏移，避开图标
                Rectangle textRect = new Rectangle(iconX + iconSize + 10, e.Bounds.Y, e.Bounds.Width - 40, e.Bounds.Height);

                TextRenderer.DrawText(g, text, listBox.Font, textRect, textColor,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left);

                // --------------------------------------------------
                // E. 绘制选中指示条 (左侧高亮竖条)
                // --------------------------------------------------
                if (isSelected)
                {
                    using (var pen = new SolidBrush(Color.FromArgb(0, 102, 204)))
                    {
                        // 在最左侧画一个 3px 宽的竖条
                        g.FillRectangle(pen, e.Bounds.X, e.Bounds.Y + 4, 3, e.Bounds.Height - 8);
                    }
                }

                // 去掉丑陋的虚线焦点框
                // e.DrawFocusRectangle(); 
            };

            // 点击项后自动关闭 Popup (模拟 ComboBox 行为)
            _lbColorSingleSelect.Click += (s, e) => { _popupColorHelper.Close(); };

            _popupColorHelper = new Popup(_lbColorSingleSelect);
            _popupColorHelper.Closed += _popupColorHelper_Closed;

            // 1. 顶部导航栏 (高度 70)
            pnlNavBar = new Panel { Dock = DockStyle.Top, Height = 70, BackColor = Color.White };
            pnlNavBar.Width = this.ClientSize.Width;

            // 底部细灰线
            Panel line = new Panel { Dock = DockStyle.Bottom, Height = 1, BackColor = Color.WhiteSmoke };
            pnlNavBar.Controls.Add(line);

            // 标题
            Label lblTitle = new Label
            {
                Text = "设备配置中心",
                Font = new Font("微软雅黑", 14, FontStyle.Bold),
                ForeColor = Color.FromArgb(50, 50, 50),
                Location = new Point(20, 20),
                AutoSize = true
            };
            pnlNavBar.Controls.Add(lblTitle);

            // 导航按钮创建方法
            Button CreateNavBtn(string text, int x)
            {
                return new Button
                {
                    Text = text,
                    Size = new Size(140, 68), // 高度撑满导航栏
                    FlatStyle = FlatStyle.Flat,
                    FlatAppearance = { BorderSize = 0, MouseOverBackColor = Color.Transparent, CheckedBackColor = Color.Transparent, MouseDownBackColor = Color.Transparent },
                    Font = new Font("微软雅黑", 10, FontStyle.Regular),
                    ForeColor = COLOR_TEXT_GRAY,
                    Location = new Point(x, 0),
                    Cursor = Cursors.Hand,
                    BackColor = Color.Transparent
                };
            }

            // 放置在右侧或中间，这里放在标题右侧
            btnTabAdded = CreateNavBtn("已添加打印机", 200);
            btnTabUnadded = CreateNavBtn("未添加打印机", 350);

            // 指示条 (初始位置)
            pnlNavIndicator = new Panel { Height = 3, Width = 80, BackColor = COLOR_PRIMARY, Top = 66 }; // 紧贴底部

            btnTabAdded.Click += (s, e) => SwitchTab(true);
            btnTabUnadded.Click += (s, e) => SwitchTab(false);

            pnlNavBar.Controls.Add(pnlNavIndicator);
            pnlNavBar.Controls.Add(btnTabAdded);
            pnlNavBar.Controls.Add(btnTabUnadded);

            this.Controls.Add(pnlNavBar);

            // 2. 底部区域 (高度 80, 浅灰背景)
            pnlBottom = new Panel { Dock = DockStyle.Bottom, Height = 80, BackColor = COLOR_BG };
            pnlBottom.Width = this.ClientSize.Width;


            lblTip = new Label
            {
                Text = "提示：此处仅显示已添加到系统的打印机。",
                AutoSize = true,
                Location = new Point(30, 30),
                Font = new Font("微软雅黑", 9),
                ForeColor = Color.DimGray
            };

            btnReload = new Button
            {
                Text = "⟳ 重新扫描设备",
                Size = new Size(140, 40),
                BackColor = COLOR_PRIMARY,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("微软雅黑", 9),
                Cursor = Cursors.Hand,
                Location = new Point(this.Width - 180, 20),
                Anchor = AnchorStyles.Top | AnchorStyles.Right, // 锚定右侧
                Visible = false
            };
            btnReload.FlatAppearance.BorderSize = 0;
            btnReload.Click += (s, e) => LoadSystemPrinters();

            pnlBottom.Controls.Add(lblTip);
            pnlBottom.Controls.Add(btnReload);
            this.Controls.Add(pnlBottom);

            // 3. 表格容器 (填充剩余空间)
            pnlGridContainer = new Panel { Dock = DockStyle.Fill, Padding = new Padding(30, 20, 30, 0) }; // 左右留白

            dgvAdded = CreateGrid(true);
            dgvUnadded = CreateGrid(false);

            pnlGridContainer.Controls.Add(dgvAdded);
            pnlGridContainer.Controls.Add(dgvUnadded);
            this.Controls.Add(pnlGridContainer);

            // --- 调整层级 (Z-Order) 修复遮挡问题 ---
            pnlGridContainer.BringToFront(); // 表格在最上层(Fill)
            pnlBottom.SendToBack();          // 底部在下层(Bottom)
            pnlNavBar.SendToBack();          // 顶部在下层(Top)
        }

        /// <summary>
        /// 切换 Tab 逻辑与样式更新
        /// </summary>
        private void SwitchTab(bool showAdded)
        {
            // 重置样式
            btnTabAdded.Font = new Font("微软雅黑", 10, FontStyle.Regular);
            btnTabAdded.ForeColor = COLOR_TEXT_GRAY;
            btnTabUnadded.Font = new Font("微软雅黑", 10, FontStyle.Regular);
            btnTabUnadded.ForeColor = COLOR_TEXT_GRAY;

            Button activeBtn = showAdded ? btnTabAdded : btnTabUnadded;

            // 激活样式
            activeBtn.Font = new Font("微软雅黑", 10, FontStyle.Bold);
            activeBtn.ForeColor = COLOR_PRIMARY;

            // 移动指示条动画效果 (直接移动)
            pnlNavIndicator.Location = new Point(activeBtn.Left + (activeBtn.Width - pnlNavIndicator.Width) / 2, 66);

            if (showAdded)
            {
                dgvAdded.Visible = true;
                dgvUnadded.Visible = false;
                lblTip.Text = "提示：您可以在此修改已添加设备的配置（纸张、颜色等），修改后请点击保存。";
                btnReload.Visible = false;
                BindAddedGrid();
            }
            else
            {
                dgvAdded.Visible = false;
                dgvUnadded.Visible = true;
                lblTip.Text = "提示：此处显示电脑系统中已安装驱动但尚未添加到本软件的打印机。";
                btnReload.Visible = true;
                BindUnaddedGrid();
            }
        }

        /// <summary>
        /// 创建并配置 DataGridView
        /// </summary>
        private DataGridView CreateGrid(bool isAddedGrid)
        {
            DataGridView dgv = new DataGridView
            {
                Dock = DockStyle.Fill,
                BackgroundColor = Color.White,
                BorderStyle = BorderStyle.None,
                AutoGenerateColumns = false,
                AllowUserToAddRows = false,
                RowHeadersVisible = false,
                ColumnHeadersHeight = 45,
                RowTemplate = { Height = 45 },
                EnableHeadersVisualStyles = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                ScrollBars = ScrollBars.Both
            };
            dgv.ColumnHeadersDefaultCellStyle.BackColor = COLOR_GRID_HEADER; dgv.ColumnHeadersDefaultCellStyle.ForeColor = Color.FromArgb(80, 80, 80);
            dgv.ColumnHeadersDefaultCellStyle.Font = new Font("微软雅黑", 10, FontStyle.Bold); dgv.ColumnHeadersDefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            dgv.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
            dgv.DefaultCellStyle.Font = new Font("微软雅黑", 9); dgv.DefaultCellStyle.ForeColor = Color.FromArgb(60, 60, 60);
            dgv.DefaultCellStyle.SelectionBackColor = COLOR_SELECTION_BG; dgv.DefaultCellStyle.SelectionForeColor = Color.Black;
            dgv.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            dgv.GridColor = Color.WhiteSmoke; dgv.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;

            // --- 列配置 ---
            dgv.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "打印机类型", DataPropertyName = "SystemDriverName", ReadOnly = true, Width = 180 });
            dgv.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "打印机名称", DataPropertyName = "DisplayName", Width = 120 });

            if (isAddedGrid)
            {
                dgv.DataSource = _bsAdded;

                // 支持双面列 (CheckBox)
                //var colDouble = new DataGridViewCheckBoxColumn
                //{
                //    HeaderText = "支持双面",
                //    DataPropertyName = "IsDoubleSidedSupported", // 绑定到模型的新属性
                //    Width = 80
                //};
                //dgv.Columns.Add(colDouble);

                // [核心修改] 将 ComboBox 改为 TextBoxColumn 以支持点击弹出 ListBox
                var colColor = new DataGridViewTextBoxColumn
                {
                    Name = "colColor", // 关键：命名列
                    HeaderText = "黑白/彩色",
                    DataPropertyName = "ConfigColor",
                    Width = 120,
                    ReadOnly = true
                };
                dgv.Columns.Add(colColor);

                // 纸张规格 (多选)
                var colPaper = new DataGridViewTextBoxColumn
                {
                    Name = "colPaper", // 关键：命名列
                    HeaderText = "纸张规格",
                    DataPropertyName = "ConfigPaper",
                    Width = 150,
                    ReadOnly = true
                };
                dgv.Columns.Add(colPaper);

                dgv.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "打印机别名", DataPropertyName = "AliasName", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
                dgv.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "状态", DataPropertyName = "Status", ReadOnly = true, Width = 80 });
                dgv.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "故障信息", DataPropertyName = "FaultInfo", ReadOnly = true, Width = 100 });

                var btnSave = new DataGridViewButtonColumn { HeaderText = "操作", Text = "保存", UseColumnTextForButtonValue = true, Width = 70, Name = "BtnSave", FlatStyle = FlatStyle.Flat };
                var btnUnbind = new DataGridViewButtonColumn { HeaderText = "", Text = "解绑", UseColumnTextForButtonValue = true, Width = 70, Name = "BtnUnbind", FlatStyle = FlatStyle.Flat };
                dgv.Columns.Add(btnSave);
                dgv.Columns.Add(btnUnbind);

                dgv.CellContentClick += DgvAdded_CellContentClick;
                dgv.CellClick += DgvAdded_CellClick; // 绑定普通单元格点击
                dgv.CellPainting += Dgv_CellPainting_Added;
            }
            else
            {
                dgv.DataSource = _bsUnadded;

                //var colDouble = new DataGridViewCheckBoxColumn
                //{
                //    HeaderText = "支持双面",
                //    DataPropertyName = "IsDoubleSidedSupported", // 绑定到模型的新属性
                //    Width = 80
                //};
                //dgv.Columns.Add(colDouble);
                // 未添加列表也增加配置列，方便添加时就选好
                var colColor = new DataGridViewTextBoxColumn { Name = "colColor", HeaderText = "黑白/彩色", DataPropertyName = "ConfigColor", Width = 120, ReadOnly = true };
                dgv.Columns.Add(colColor);

                var colPaper = new DataGridViewTextBoxColumn { Name = "colPaper", HeaderText = "纸张规格", DataPropertyName = "ConfigPaper", Width = 150, ReadOnly = true };
                dgv.Columns.Add(colPaper);

                dgv.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "打印机别名", DataPropertyName = "AliasName", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
                dgv.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "状态", DataPropertyName = "Status", ReadOnly = true, Width = 80 });
                dgv.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "故障信息", DataPropertyName = "FaultInfo", ReadOnly = true, Width = 100 });

                var btnAdd = new DataGridViewButtonColumn { HeaderText = "操作", Text = "添加", UseColumnTextForButtonValue = true, Width = 80, Name = "BtnAdd", FlatStyle = FlatStyle.Flat };
                dgv.Columns.Add(btnAdd);

                dgv.CellContentClick += DgvUnadded_CellContentClick;
                dgv.CellClick += DgvAdded_CellClick; // 复用点击逻辑
                dgv.CellPainting += Dgv_CellPainting_Unadded;
            }

            dgv.CellMouseEnter += Dgv_CellMouseEnter; dgv.CellMouseLeave += Dgv_CellMouseLeave; dgv.CellMouseDown += Dgv_CellMouseDown; dgv.CellMouseUp += Dgv_CellMouseUp; dgv.CellFormatting += Dgv_CellFormatting;
            return dgv;
        }

        private void DgvAdded_CellClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0 || e.ColumnIndex < 0) return;
            var dgv = (DataGridView)sender;
            if (e.RowIndex >= dgv.Rows.Count) return;

            string colName = dgv.Columns[e.ColumnIndex].Name;

            // 1. 处理【纸张多选】
            if (colName == "colPaper")
            {
                var cell = dgv.Rows[e.RowIndex].Cells[e.ColumnIndex];
                string currentVal = cell.Value?.ToString() ?? "";

                // 回显
                for (int i = 0; i < _clbPaperMultiSelect.Items.Count; i++)
                {
                    string item = _clbPaperMultiSelect.Items[i].ToString();
                    _clbPaperMultiSelect.SetItemChecked(i, currentVal.Contains(item));
                }

                _clbPaperMultiSelect.Width = cell.Size.Width;
                _clbPaperMultiSelect.Height = 150;
                _popupPaperHelper.Size = _clbPaperMultiSelect.Size;

                ShowPopup(dgv, e.RowIndex, e.ColumnIndex, _popupPaperHelper);
            }
            // 2. 处理【颜色单选】
            else if (colName == "colColor")
            {
                var cell = dgv.Rows[e.RowIndex].Cells[e.ColumnIndex];
                string currentVal = cell.Value?.ToString() ?? "";

                // 回显
                _lbColorSingleSelect.SelectedIndex = -1;
                for (int i = 0; i < _lbColorSingleSelect.Items.Count; i++)
                {
                    if (_lbColorSingleSelect.Items[i].ToString() == currentVal)
                    {
                        _lbColorSingleSelect.SelectedIndex = i;
                        break;
                    }
                }

                _lbColorSingleSelect.Width = cell.Size.Width;
                _popupColorHelper.Size = _lbColorSingleSelect.Size;

                ShowPopup(dgv, e.RowIndex, e.ColumnIndex, _popupColorHelper);
            }
        }

        // 辅助：显示 Popup 并记录上下文
        private void ShowPopup(DataGridView dgv, int rowIndex, int colIndex, Popup popup)
        {
            Rectangle cellRect = dgv.GetCellDisplayRectangle(colIndex, rowIndex, true);
            Point screenPoint = dgv.PointToScreen(new Point(cellRect.Left, cellRect.Bottom));

            _editingContext = new Tuple<DataGridView, int>(dgv, rowIndex);
            popup.Show(screenPoint);
        }

        // [核心] 纸张回写逻辑
        private void _popupPaperHelper_Closed(object sender, ToolStripDropDownClosedEventArgs e)
        {
            if (_editingContext != null)
            {
                var dgv = _editingContext.Item1;
                var rowIndex = _editingContext.Item2;

                if (rowIndex >= 0 && rowIndex < dgv.Rows.Count)
                {
                    // 获取当前操作的设备
                    PrinterDevice device = null;
                    BindingSource bs = null;
                    if (dgv == dgvAdded) { device = ManagedDevices[rowIndex]; bs = _bsAdded; }
                    else if (dgv == dgvUnadded) { device = _unmanagedDevices[rowIndex]; bs = _bsUnadded; }

                    if (device != null)
                    {
                        // 收集纸张
                        List<string> selected = new List<string>();
                        foreach (var item in _clbPaperMultiSelect.CheckedItems) selected.Add(item.ToString());
                        string newVal = string.Join(",", selected);

                        // 更新属性
                        device.ConfigPaper = newVal;
                        bs.ResetBindings(false);
                    }
                }
                _editingContext = null;
            }
        }

        // [核心] 颜色回写逻辑
        private void _popupColorHelper_Closed(object sender, ToolStripDropDownClosedEventArgs e)
        {
            if (_editingContext != null)
            {
                var dgv = _editingContext.Item1;
                var rowIndex = _editingContext.Item2;

                if (rowIndex >= 0 && rowIndex < dgv.Rows.Count)
                {
                    PrinterDevice device = null;
                    BindingSource bs = null;
                    if (dgv == dgvAdded) { device = ManagedDevices[rowIndex]; bs = _bsAdded; }
                    else if (dgv == dgvUnadded) { device = _unmanagedDevices[rowIndex]; bs = _bsUnadded; }

                    if (device != null)
                    {
                        // 获取选中的颜色
                        if (_lbColorSingleSelect.SelectedItem != null)
                        {
                            string newVal = _lbColorSingleSelect.SelectedItem.ToString();
                            device.ConfigColor = newVal;
                            bs.ResetBindings(false);
                        }
                    }
                }
                _editingContext = null;
            }
        }



        // --- 鼠标事件处理逻辑 ---
        private void Dgv_CellMouseEnter(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex >= 0 && e.ColumnIndex >= 0)
            {
                _hotRowIndex = e.RowIndex;
                _hotColumnIndex = e.ColumnIndex;
                ((DataGridView)sender).InvalidateCell(e.ColumnIndex, e.RowIndex);
            }
        }


        private void Dgv_CellMouseLeave(object sender, DataGridViewCellEventArgs e)
        {
            var dgv = sender as DataGridView;
            // 安全重置状态
            if (_hotRowIndex >= 0 && _hotRowIndex < dgv.Rows.Count && _hotColumnIndex >= 0)
            {
                int r = _hotRowIndex;
                int c = _hotColumnIndex;
                _hotRowIndex = -1;
                _hotColumnIndex = -1;
                try { dgv.InvalidateCell(c, r); } catch { }
            }
            else
            {
                _hotRowIndex = -1;
                _hotColumnIndex = -1;
            }
        }

        private void Dgv_CellMouseDown(object sender, DataGridViewCellMouseEventArgs e)
        {
            if (e.RowIndex >= 0 && e.ColumnIndex >= 0)
            {
                _isMouseDown = true;
                ((DataGridView)sender).InvalidateCell(e.ColumnIndex, e.RowIndex);
            }
        }

        private void Dgv_CellMouseUp(object sender, DataGridViewCellMouseEventArgs e)
        {
            _isMouseDown = false; // 无论如何先重置按下状态

            if (e.RowIndex >= 0 && e.ColumnIndex >= 0)
            {
                var dgv = (DataGridView)sender;
                if (e.RowIndex < dgv.Rows.Count && e.ColumnIndex < dgv.Columns.Count)
                {
                    dgv.InvalidateCell(e.ColumnIndex, e.RowIndex);
                }
            }
        }

        // --- 绘图逻辑 ---

        // 辅助方法：获取当前按钮颜色（处理悬停和点击）
        private Color GetButtonColor(Color baseColor, int rowIndex, int colIndex)
        {
            // 如果是当前热点单元格
            if (rowIndex == _hotRowIndex && colIndex == _hotColumnIndex)
            {
                if (_isMouseDown)
                    return ControlPaint.Dark(baseColor, 0.1f); // 按下变暗
                else
                    return ControlPaint.Light(baseColor, 0.2f); // 悬停变亮
            }
            return baseColor; // 正常颜色
        }


        //精确判断背景色
        private Color GetRowBackgroundColor(DataGridView dgv, int rowIndex, DataGridViewElementStates state)
        {
            if (rowIndex < 0 || rowIndex >= dgv.Rows.Count)
                return Color.White;
            // 优先检查行选中状态
            bool isRowSelected = dgv.Rows[rowIndex].Selected;
            // 其次检查单元格自身状态 (保险起见)
            bool isCellSelected = (state & DataGridViewElementStates.Selected) != 0;

            if (isRowSelected || isCellSelected)
                return COLOR_SELECTION_BG; // 淡蓝色
            else
                return Color.White; // 白色
        }

        private void DrawCustomButton(DataGridViewCellPaintingEventArgs e, Color btnColor, string text)
        {
            // 1. 背景
            Color backColor = GetRowBackgroundColor(dgvAdded, e.RowIndex, e.State);
            using (Brush backBrush = new SolidBrush(backColor)) { e.Graphics.FillRectangle(backBrush, e.CellBounds); }

            // 2. 按钮体
            var btnRect = new Rectangle(e.CellBounds.X + 5, e.CellBounds.Y + 8, e.CellBounds.Width - 10, e.CellBounds.Height - 16);
            Color finalColor = GetButtonColor(btnColor, e.RowIndex, e.ColumnIndex);

            using (SolidBrush brush = new SolidBrush(finalColor)) { e.Graphics.FillRectangle(brush, btnRect); }

            // 3. 文字
            int textOffset = (_isMouseDown && e.RowIndex == _hotRowIndex && e.ColumnIndex == _hotColumnIndex) ? 1 : 0;
            Rectangle textRect = new Rectangle(btnRect.X, btnRect.Y + textOffset, btnRect.Width, btnRect.Height);
            TextRenderer.DrawText(e.Graphics, text, e.CellStyle.Font, textRect, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

            e.Handled = true;
        }

        private void Dgv_CellPainting_Added(object sender, DataGridViewCellPaintingEventArgs e)
        {
            if (e.RowIndex < 0 || e.ColumnIndex < 0) return;
            string colName = dgvAdded.Columns[e.ColumnIndex].Name;

            if (colName == "BtnSave") DrawCustomButton(e, COLOR_BTN_SAVE, "保存");
            else if (colName == "BtnUnbind") DrawCustomButton(e, COLOR_BTN_DELETE, "解绑");
            //else if (colName == "BtnConfig") DrawCustomButton(e, COLOR_BTN_CONFIG, "配置"); // [新增] 配置按钮
        }

        private void Dgv_CellPainting_Unadded(object sender, DataGridViewCellPaintingEventArgs e)
        {
            if (e.RowIndex < 0 || e.ColumnIndex < 0) return;
            string colName = dgvUnadded.Columns[e.ColumnIndex].Name;
            if (colName == "BtnAdd") DrawCustomButton(e, COLOR_BTN_ADD, "添加");
        }

        // 状态列文字变色逻辑
        private void Dgv_CellFormatting(object sender, DataGridViewCellFormattingEventArgs e)
        {
            var dgv = sender as DataGridView;
            if (dgv.Columns[e.ColumnIndex].DataPropertyName == "Status" && e.Value != null)
            {
                string status = e.Value.ToString();
                if (status == "正常" || status == "闲置") e.CellStyle.ForeColor = Color.SeaGreen;
                else if (status == "故障") e.CellStyle.ForeColor = Color.Red;
                else if (status == "工作中") e.CellStyle.ForeColor = COLOR_PRIMARY;
            }
        }

        private void LoadSystemPrinters()
        {
            _unmanagedDevices.Clear();
            // 扫描系统所有打印机
            foreach (string printerName in PrinterSettings.InstalledPrinters)
            {
                // 如果不在已管理列表中，则加入未管理列表
                if (!ManagedDevices.Exists(d => d.SystemDriverName == printerName))
                {
                    _unmanagedDevices.Add(new PrinterDevice { SystemDriverName = printerName, DisplayName = "新设备", DispatchRules = "A4:黑白:双面", IsDoubleSidedSupported = true, Status = "正常", IsManaged = false });
                }
            }
            if (dgvUnadded.Visible) _bsUnadded.ResetBindings(false);
            MessageBox.Show("系统打印机列表已刷新", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void BindAddedGrid()
        {
            _bsAdded.ResetBindings(false);
        }
        private void BindUnaddedGrid()
        {
            _bsUnadded.ResetBindings(false);
        }

        // --- 事件处理 ---
        // 点击 "添加"
        private async void DgvUnadded_CellContentClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0 || e.ColumnIndex < 0) return; // 额外安全检查
            if (dgvUnadded.Columns[e.ColumnIndex].Name != "BtnAdd") return;

            // 获取当前对象
            var device = (PrinterDevice)_bsUnadded.Current;

            // 1. 从未添加列表移除 (BindingSource 会处理 UI 更新)
            _bsUnadded.RemoveCurrent();

            // 2. 加入到已添加列表
            device.IsManaged = true;
            if (device.DisplayName == "新设备") device.DisplayName = (ManagedDevices.Count + 1) + "号机";

            _bsAdded.Add(device); // 自动更新 dgvAdded

            _saveCallback?.Invoke();

            try
            {
                var result = await _apiService.AddDevice(device);
                if (result.Id > 0)
                {
                    device.Id = result.Id; MessageBox.Show($"设备 [{device.SystemDriverName}] 已成功添加！", "添加成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
            }
            catch { }

            // 失败回滚
            _bsAdded.Remove(device);
            device.IsManaged = false;
            _bsUnadded.Add(device);
            MessageBox.Show($"设备添加失败，请检查网络。", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }


        // 点击 "保存" 或 "解绑"
        private async void DgvAdded_CellContentClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0) return;
            var device = ManagedDevices[e.RowIndex];
            string colName = dgvAdded.Columns[e.ColumnIndex].Name;

            if (colName == "BtnSave")
            {
                if (string.IsNullOrEmpty(device.ConfigPaper))
                {
                    MessageBox.Show($"请选择纸张规格！", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                dgvAdded.EndEdit();
                _bsAdded.EndEdit();
                // TODO: 调用云端接口更新设备配置 (API: /api/device/update)
                var response = await _apiService.UpdateDevice(device);
                if (response.IsSuccess)
                {
                    // 触发保存回调
                    _saveCallback?.Invoke();
                    // 刷新一下显示，确保卡片上也更新了
                    _bsAdded.ResetBindings(false);
                    MessageBox.Show($"设备 [{device.DisplayName}] 配置已保存！", "成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                else
                {
                    Logger.Error($"更新设备信息失败：{response.Message},参数：{JsonConvert.SerializeObject(device)}");
                    MessageBox.Show("保存失败：" + response.Message);
                }
            }
            else if (colName == "BtnUnbind")
            {
                if (MessageBox.Show($"确定要解绑设备 [{device.DisplayName}] 吗？\n解绑后将不再接收该设备的订单分配。", "确认解绑", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                {
                    // TODO: 调用云端接口解绑设备 (API: /api/device/unbind)
                    var response = await _apiService.UnbindDevice(device);
                    if (response.IsSuccess)
                    {
                        // 使用 BindingSource 移除，避免索引问题
                        _bsAdded.RemoveCurrent();
                        device.IsManaged = false;
                        _unmanagedDevices.Add(device);
                        BindAddedGrid();
                        // 触发保存回调
                        _saveCallback?.Invoke();
                        MessageBox.Show("解绑成功！");
                    }
                    else
                    {
                        Logger.Error($"解绑设备失败：{response.Message},参数:{JsonConvert.SerializeObject(device)}");
                        MessageBox.Show("解绑失败：" + response.Message);
                    }

                }
            }
           
        }
    }

    // 简易 Popup 辅助类 (用于承载 CheckedListBox)
    // 这是一个标准的 WinForms ToolStripDropDown 封装，允许在点击处弹出任意 Control
    public class Popup : ToolStripDropDown
    {
        private ToolStripControlHost _host;
        public Popup(Control content)
        {
            if (content == null) throw new ArgumentNullException("content");
            this.Padding = Padding.Empty;
            this.Margin = Padding.Empty;
            _host = new ToolStripControlHost(content);
            _host.Padding = Padding.Empty;
            _host.Margin = Padding.Empty;
            _host.AutoSize = false;
            this.Items.Add(_host);
        }
    }
}
