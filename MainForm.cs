using Newtonsoft.Json;
using PrintApp.Controls;
using PrintApp.Model;
using PrintApp.Services;
using PrintApp.Utils;
using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PrintApp
{
    /// <summary>
    /// 主窗体
    /// 功能：整合订单生产列表、设备监控卡片流，协调数据加载和窗口跳转
    /// </summary>
    public partial class MainForm : Form
    {
        // --- UI 控件定义 ---
        private Panel pnlNavBar;       // 顶部自定义导航栏
        private Panel pnlContent;      // 内容容器
        private TabControl tabControl;
        private TabPage tabProduction; // 生产页
        private TabPage tabDevice;     // 设备页

        // --- 生产页内部的 TabControl ---
        private TabControl tabInnerOrders;
        private TabPage tpPending; // 待生产
        private TabPage tpPrinted; // 已完成

        // --- 导航按钮 ---
        private Button btnNavProduction;
        private Button btnNavDevice;
        private Button btnNavSettings;// 设置按钮
        private ContextMenuStrip cmsSettings; // 设置下拉菜单
        private Panel pnlNavIndicator; // 导航选中指示条

        // 生产页控件
        private TextBox txtSearchOrderNo;
        private DateTimePicker dtpStart, dtpEnd;
        private Button btnQuery;

        // 使用自定义的 ToggleSwitch
        private ToggleSwitch chkAutoReceive; // 接单开关
        private DataGridView dgvOrders;

        // 已完成页控件
        private DataGridView dgvPrintedOrders; // 已完成表格
        private Button btnRefreshPrinted; // 刷新按钮
        private Label lblPrintedSummary;  // 统计标签

        // 设备页控件
        private FlowLayoutPanel flpDeviceContainer; // 卡片容器
        private Label lblDeviceSummary; // 顶部统计
        private Button btnManageBottom; // 底部管理按钮
        private FlowLayoutPanel flpLegend; // 顶部图例容器

        // [布局常量] 卡片宽度 + 右边距 (用于居中计算)
        private const int ITEM_FULL_WIDTH = 290 + 30;

        // 状态栏控件
        private StatusStrip statusStrip;
        private ToolStripStatusLabel lblUser, lblRunStatus, lblPrintedCount, lblPendingCount, lblStatus;

        // 服务实例
        private ApiService _apiService;
        private DeviceStorageService _storageService;
        // 下载服务实例
        private OrderDownloadService _downloadService;
        //打印机状态监控服务
        private LocalPrinterMonitor _printerMonitor;

        //打印服务
        private PrintService _printService;
        private LocalHistoryService _historyService;

        // 数据缓存
        private List<PrintOrder> orderList = new List<PrintOrder>();
        private List<PrinterDevice> deviceList = new List<PrinterDevice>();
        private List<PrintOrder> printedList = new List<PrintOrder>(); // [新增] 已完成列表

        //正在处理中的订单ID集合 (防止轮询重复触发)
        private HashSet<string> _printingOrderIds = new HashSet<string>();
        // [新增] 下载并发限制信号量 (限制同时下载5个，避免卡死UI或网络)
        private SemaphoreSlim _downloadSemaphore = new SemaphoreSlim(5);
        // [新增] 设备分配锁 (防止多线程同时分配同一台空闲机器)
        private readonly object _allocationLock = new object();
        // [修改] 将 object 锁改为 SemaphoreSlim 以支持 async/await
        private SemaphoreSlim _allocationSemaphore = new SemaphoreSlim(1, 1);

        // 下载路径配置
        private string _downloadPath;
        private string _apiBaseUrl;
        private int _pollingIntervalSeconds = 60; // 默认 60秒轮询一次
        private System.Windows.Forms.Timer _orderPollingTimer;
        private bool _isPolling = false; // 防重入锁

        private bool _useLocalTestOrders = false; // 本地测试模式开关

        // 状态监控定时器
        private System.Windows.Forms.Timer _statusPollingTimer;

        private const string CONFIG_FILE = "config.ini";
        private const string TEST_DATA_FILE = "test_orders.json"; // 测试数据文件名

        // [业务规则常量]
        private const int MAX_PRINTER_CAPACITY_PER_HOUR = 3000; // 单机每小时产能
        private int MAX_DEVICE_LIMIT = 5; // 

        // --- 配色常量 ---
        private readonly Color COLOR_PRIMARY = Color.FromArgb(22, 155, 213); // 主题蓝
        private readonly Color COLOR_BG = Color.WhiteSmoke;
        private readonly Color COLOR_GRID_HEADER = Color.FromArgb(245, 247, 250);
        //记录上次上报可用性的日期
        private DateTime _lastAvailabilityReportDate = DateTime.MinValue;

        public MainForm()
        {
            Logger.Info($"启动自动打印主程序");
            this.WindowState = FormWindowState.Maximized;
            this.Text = "新印智能生产系统";
            this.Size = new Size(1280, 850);
            this.StartPosition = FormStartPosition.CenterScreen;
            this.BackColor = Color.White;

            LoadConfig();

            _apiService = new ApiService(); // 初始化服务
            _storageService = new DeviceStorageService(); //  初始化存储服务
            _downloadService = new OrderDownloadService();
            _printService = new PrintService();
            _historyService = new LocalHistoryService(); // 初始化历史服务

            //初始化监控服务
            _printerMonitor = new LocalPrinterMonitor();
            _printerMonitor.OnStatusChanged += PrinterMonitor_OnStatusChanged;

            // 初始化订单轮询定时器
            _orderPollingTimer = new System.Windows.Forms.Timer();
            _orderPollingTimer.Interval = _pollingIntervalSeconds * 1000;
            _orderPollingTimer.Tick += OrderPollingTimer_Tick;

            InitializeUI();

            // 界面加载后，自动获取一次数据
            this.Load += async (s, e) =>
            {
                CheckDownloadPathConfiguration();
                //加载允许的设备数量
                await GetShopInfo();
                // 从本地文件加载设备配置
                LoadDeviceDataFromLocal();
                //执行启动检查：补报昨天数据 -> 重置为今天
                await PerformStartupChecks();
                //加载订单
                await LoadOrdersFromCloud();
                // [启动] 开启后台监控,监控打印机状态
                _printerMonitor.Start();
                // 启动监控
                StartStatusPolling();
            };

            this.FormClosing += (s, e) =>
            {
                try
                {
                    Logger.Info("主程序正在关闭...");
                    _printerMonitor.Stop();
                }
                catch (Exception ex)
                {
                    Logger.Error("关闭程序时异常", ex);
                }
            };
            // 退出时停止
        }

        // 启动时的路径检查逻辑
        private void CheckDownloadPathConfiguration()
        {
            // 如果路径为空（LoadConfig没读到），或者路径不存在
            if (string.IsNullOrEmpty(_downloadPath) || !Directory.Exists(_downloadPath))
            {
                MessageBox.Show("检测到您尚未配置【订单文件下载路径】。\n为了保证自动打印功能正常运行，请先配置文件的保存位置。",
                                "系统初始化提示", MessageBoxButtons.OK, MessageBoxIcon.Information);

                // 调用配置弹窗
                ConfigureDownloadPath();
            }

            // 如果用户取消了配置（依然为空），则强制设置一个默认路径兜底，防止程序报错
            if (string.IsNullOrEmpty(_downloadPath))
            {
                _downloadPath = Path.Combine(Application.StartupPath, "Downloads");
                if (!Directory.Exists(_downloadPath)) Directory.CreateDirectory(_downloadPath);

                // 保存这个默认值，以免下次还弹
                SaveConfig();
            }
        }

        // 统一的路径配置方法
        private void ConfigureDownloadPath()
        {
            using (FolderBrowserDialog fbd = new FolderBrowserDialog())
            {
                fbd.Description = $"请选择订单文件自动下载保存的文件夹：\n当前: {(_downloadPath ?? "未设置")}";
                if (!string.IsNullOrEmpty(_downloadPath) && Directory.Exists(_downloadPath))
                {
                    fbd.SelectedPath = _downloadPath;
                }

                if (fbd.ShowDialog() == DialogResult.OK)
                {
                    _downloadPath = fbd.SelectedPath;
                    SaveConfig(); // 保存配置
                    MessageBox.Show("路径设置成功！\n文件将保存至：" + _downloadPath, "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
        }

        private async Task GetShopInfo()
        {
            var shopResponse = await _apiService.getShopInfo();
            if (shopResponse != null)
            {
                MAX_DEVICE_LIMIT = string.IsNullOrEmpty(shopResponse.Data.FullyEquipment) ? MAX_DEVICE_LIMIT : Convert.ToInt32(shopResponse.Data.FullyEquipment);
            }

        }

        // --- 定时器逻辑 ---
        private void StartStatusPolling()
        {
            Logger.Info($"启动每日上报定时器");
            _statusPollingTimer = new System.Windows.Forms.Timer();
            _statusPollingTimer.Interval = 5000; // 5秒
            _statusPollingTimer.Tick += StatusPollingTimer_Tick;
            _statusPollingTimer.Start();

            _printerMonitor.Start();
            UpdateMonitorTargets();
        }

        private async void StatusPollingTimer_Tick(object sender, EventArgs e)
        {
            // 检查是否到了晚上 11 点，需要上报
            await CheckAndReportDailyAvailability();
            await CheckAndReportDailySpeed();

            // 检查跨天重置 (防止软件一直开着过夜，第二天数据没清零)
            if (DateTime.Now.Hour == 0 && DateTime.Now.Minute < 5) // 每天0点过一点检查一次
            {
                CheckAndResetDailyCounts();
            }
        }

        // --- [核心逻辑] 启动检查与补报 ---
        private async Task PerformStartupChecks()
        {
            DateTime today = DateTime.Today;
            DateTime yesterday = today.AddDays(-1);

            // 检查：如果上次上报日期早于今天 (说明今天还没报，甚至昨天可能也没报)
            // 重点检查昨天的补报
            if (_lastAvailabilityReportDate.Date < today)
            {
                // 如果 config 记录的最后上报日期比昨天还早，说明昨天漏报了
                // 并且，我们需要检查 deviceList 里的数据是否属于昨天 (LastResetDate == Yesterday)
                // 如果 LastResetDate 是昨天，说明数据还没清零，正好可以用来补报

                // 简单判断：只要最后上报日期不是昨天，就尝试补报昨天
                if (_lastAvailabilityReportDate.Date < yesterday)
                {
                    // 构造补报时间：昨天的 23:00
                    DateTime makeUpTime = yesterday.AddHours(23);

                    // 统计内存中的数据 (假设这些数据是昨天的积累)
                    int availableCount = deviceList.Count(d => d.IsManaged && !d.IsDisabled && d.Status != "故障");
                    int unavailableCount = deviceList.Count(d => d.IsManaged && (d.IsDisabled || d.Status == "故障"));

                    if (availableCount + unavailableCount > 0)
                    {
                        try
                        {
                            var res = await _apiService.ReportDeviceStatusAsync(availableCount.ToString(), unavailableCount);
                            if (res.IsSuccess)
                            {
                                // 补报成功，将记录更新为昨天 (表示昨天已搞定)
                                _lastAvailabilityReportDate = yesterday;
                                SaveConfig();
                            }
                        }
                        catch { /* 网络错误忽略，下次启动再试 */ }
                    }
                }
            }

            // [同步] 检查并补报昨天的打印速度
            await CheckAndReportDailySpeed();

            // [重置] 补报工作完成后，检查数据日期，如果是旧的就清零，开始新的一天
            CheckAndResetDailyCounts();
        }

        /// <summary>
        /// 每日上报速度逻辑
        /// </summary>
        /// <returns></returns>
        private async Task CheckAndReportDailySpeed()
        {
            bool hasUpdate = false;
            DateTime today = DateTime.Today;

            foreach (var device in deviceList)
            {
                if (!device.IsManaged) continue;

                // 如果该设备上次上报日期早于今天 (说明有旧数据待报)
                // 这里的逻辑不仅处理当天的23点，也处理补报
                if (device.LastSpeedReportDate.Date < today)
                {
                    // 如果是补报模式(启动时)，或者到了晚上23点
                    // 启动时 PerformStartupChecks 会调用这里，此时 Time 可能是早上，但也需要把旧数据报上去

                    // 为了区分“补报旧数据”和“不到时间不报今天数据”：
                    // 1. 如果 LastSpeedReportDate < 昨天：肯定是补报，立即执行
                    // 2. 如果 LastSpeedReportDate == 昨天：说明昨天报过了，现在等今天的 23:00

                    bool isMakeUp = device.LastSpeedReportDate.Date < today.AddDays(-1);
                    bool isTimeForToday = DateTime.Now.Hour >= 23;

                    if (isMakeUp || isTimeForToday)
                    {
                        if (device.Id > 0)
                        {
                            try
                            {
                                int actualSpeedPpm = 0;
                                // 避免除零
                                if (device.DailyWorkSeconds > 60)
                                {
                                    double minutes = device.DailyWorkSeconds / 60.0;
                                    actualSpeedPpm = (int)(device.DailyPrintedPages / minutes);
                                }
                                else
                                {
                                    // 工时太短数据不准，使用配置的理论速度兜底，或者报0
                                    actualSpeedPpm = device.PrintSpeed;
                                }

                                var res = await _apiService.reportEquipmentSpeed(device.Id.ToString(), actualSpeedPpm);
                                if (res.IsSuccess)
                                {
                                    // 上报了时长
                                    float hours = (float)(device.DailyWorkSeconds / 3600.0);
                                    await _apiService.reportEquipmentDuration(device.Id, hours);

                                    // 更新上报日期
                                    device.LastSpeedReportDate = today;
                                    hasUpdate = true;
                                }
                            }
                            catch { }
                        }
                    }
                }
            }

            if (hasUpdate)
            {
                _storageService.Save(deviceList);
            }
        }

        // 每日上报设备可用性统计
        private async Task CheckAndReportDailyAvailability()
        {
            // 如果今天已经上报过，则跳过
            if (_lastAvailabilityReportDate.Date == DateTime.Today) return;

            if (DateTime.Now.Hour < 23) return;

            // 1. 计算可用设备 (已管理 + 未禁用 + 非故障)
            // 注意：闲置、工作中 都属于可用
            int availableCount = deviceList.Count(d => d.IsManaged && !d.IsDisabled && d.Status != "故障");

            // 2. 计算不可用设备 (已管理 + (禁用 OR 故障))
            int unavailableCount = deviceList.Count(d => d.IsManaged && (d.IsDisabled || d.Status == "故障"));

            // 只有当有设备数据时才上报，避免首次安装空数据上报
            if (availableCount + unavailableCount > 0)
            {
                try
                {
                    var res = await _apiService.ReportDeviceStatusAsync(availableCount.ToString(), unavailableCount);
                    if (res.IsSuccess)
                    {
                        // 上报成功，更新日期并保存到配置文件
                        _lastAvailabilityReportDate = DateTime.Today;
                        SaveConfig();
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"可用性上报失败: {ex.Message}");
                    Logger.Error($"每日上报设备可用性统计失败: {ex.Message}");
                }
            }
        }


        /// <summary>
        /// 定时轮询事件
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private async void OrderPollingTimer_Tick(object sender, EventArgs e)
        {
            // 如果正在处理中或开关已关闭，则跳过
            if (_isPolling || !chkAutoReceive.Checked) return;

            //try
            //{
            //_isPolling = true;
            // 静默加载订单，不弹窗报错以免打扰用户
            await LoadOrdersFromCloud(isSilent: true);
            //}
            //finally
            //{
            //    _isPolling = false;
            //}
        }

        /// <summary>
        /// 处理状态变更事件
        /// </summary>
        /// <param name="driverName"></param>
        /// <param name="status"></param>
        /// <param name="faultInfo"></param>
        private void PrinterMonitor_OnStatusChanged(string driverName, string status, string faultInfo)
        {
            // 因为事件是在后台线程触发的，必须 Invoke 到 UI 线程
            this.Invoke((MethodInvoker)async delegate
            {
                var device = deviceList.FirstOrDefault(d => d.SystemDriverName == driverName);
                if (device != null && device.IsManaged && !device.IsDisabled)
                {
                    // 1. 更新本地内存状态
                    // 注意：如果正在模拟打印(工作中)，不要轻易被"闲置"状态覆盖，除非是故障
                    if (device.Status == "工作中" && status == "闲置")
                    {
                        // 忽略：正在模拟打印任务时，物理打印机可能间歇性闲置，不打断业务逻辑
                    }
                    else
                    {
                        device.Status = status;
                        device.FaultInfo = faultInfo;

                        // 2. 刷新 UI
                        RefreshDeviceListDisplay();
                    }

                }
            });
        }

        /// <summary>
        /// 加载本地配置
        /// </summary>
        private void LoadConfig()
        {
            try
            {
                string configPath = Path.Combine(Application.StartupPath, CONFIG_FILE);
                if (File.Exists(configPath))
                {
                    string[] lines = File.ReadAllLines(configPath);
                    foreach (var line in lines)
                    {
                        string cleanLine = line.Trim();
                        if (cleanLine.StartsWith("DownloadPath="))
                        {
                            _downloadPath = cleanLine.Substring("DownloadPath=".Length);
                        }
                        else if (cleanLine.StartsWith("PollingInterval="))
                        {
                            if (int.TryParse(cleanLine.Substring("PollingInterval=".Length), out int interval))
                            {
                                if (interval > 0) _pollingIntervalSeconds = interval;
                            }
                        }
                        else if (cleanLine.StartsWith("LastAvailReport="))
                        {
                            if (DateTime.TryParse(cleanLine.Substring("LastAvailReport=".Length), out DateTime date))
                            {
                                _lastAvailabilityReportDate = date;
                            }
                        }
                        else if (cleanLine.StartsWith("UseLocalTestOrders="))
                        {
                            bool.TryParse(cleanLine.Substring("UseLocalTestOrders=".Length), out _useLocalTestOrders);
                        }
                        else if (cleanLine.StartsWith("ApiBaseUrl="))
                        {
                            string url = cleanLine.Substring("ApiBaseUrl=".Length).Trim();
                            if (!string.IsNullOrEmpty(url)) _apiBaseUrl = url;
                        }
                    }
                }
            }
            catch { }

            if (_pollingIntervalSeconds <= 0) _pollingIntervalSeconds = 5;

            // 如果开启了测试模式，更新标题提醒
            if (_useLocalTestOrders)
            {
                this.Text += " [⚠ 本地数据测试模式]";
            }
        }

        /// <summary>
        /// 保存本地配置
        /// </summary>
        private void SaveConfig()
        {
            try
            {
                string configPath = Path.Combine(Application.StartupPath, CONFIG_FILE);
                List<string> lines = new List<string>();
                lines.Add($"DownloadPath={_downloadPath}");
                lines.Add($"ApiBaseUrl={_apiBaseUrl}");
                lines.Add($"PollingInterval={_pollingIntervalSeconds}"); // 保存轮询时间
                lines.Add($"LastAvailReport={_lastAvailabilityReportDate:yyyy-MM-dd}");// 保存日期
                File.WriteAllLines(configPath, lines);
            }
            catch (Exception ex)
            {
                MessageBox.Show("保存配置失败: " + ex.Message);
            }
        }

        /// <summary>
        ///  从本地 XML 加载设备
        /// </summary>
        private void LoadDeviceDataFromLocal()
        {
            var loadedDevices = _storageService.Load();

            if (loadedDevices != null && loadedDevices.Count > 0)
            {
                deviceList = loadedDevices;
                // 检查是否跨天
                CheckAndResetDailyCounts();
            }
            else
            {
                // 第一次运行或文件不存在，加载一些空列表或者模拟数据（这里设为空）
                deviceList = new List<PrinterDevice>();
            }

            RefreshDeviceListDisplay();
            // 告诉监控服务我们要盯着哪些打印机
            UpdateMonitorTargets();
        }

        /// <summary>
        /// 跨天重置逻辑
        /// </summary>
        private void CheckAndResetDailyCounts()
        {
            DateTime today = DateTime.Today;
            bool hasChanged = false;

            foreach (var device in deviceList)
            {
                // 如果上次重置日期不是今天，则重置计数
                if (device.LastResetDate.Date != today)
                {
                    device.DailyPrintedCount = 0;
                    device.DailyPrintedPages = 0;
                    device.DailyWorkSeconds = 0;
                    device.LastResetDate = today;
                    hasChanged = true;
                }
            }

            // 如果有重置，立即保存更新后的状态
            if (hasChanged)
            {
                _storageService.Save(deviceList);
            }
        }

        private void UpdateMonitorTargets()
        {
            var drivers = deviceList.Where(d => d.IsManaged).Select(d => d.SystemDriverName).ToList();
            _printerMonitor.UpdateMonitoredDevices(drivers);
        }

        private void InitializeUI()
        {
            // TabControl (隐藏头部，仅作为容器切换)
            tabControl = new TabControl { Dock = DockStyle.Fill, Padding = new Point(0, 0) };
            //  隐藏原生 Tab 标签
            tabControl.Appearance = TabAppearance.FlatButtons;
            tabControl.ItemSize = new Size(0, 1);
            tabControl.SizeMode = TabSizeMode.Fixed;

            tabProduction = new TabPage { BackColor = Color.White, Padding = new Padding(0) };
            tabDevice = new TabPage { BackColor = COLOR_BG, Padding = new Padding(0) }; // 设备页用浅灰背景区分

            tabControl.TabPages.AddRange(new TabPage[] { tabProduction, tabDevice });

            // 初始化自定义导航栏
            InitNavBar();

            // 底部状态栏
            InitStatusBar();

            // 组装主界面布局,将 TabControl 放入内容容器
            pnlContent = new Panel { Dock = DockStyle.Fill };
            pnlContent.Controls.Add(tabControl);

            this.Controls.Add(pnlContent);
            this.Controls.Add(pnlNavBar); // 导航栏在顶部
            this.Controls.Add(statusStrip); // 状态栏在底部

            // 初始化各页面
            InitProductionTab();
            InitDeviceTab();
        }

        private void InitNavBar()
        {
            pnlNavBar = new Panel { Dock = DockStyle.Top, Height = 60, BackColor = Color.White };
            pnlNavBar.Width = this.ClientSize.Width;
            // 添加底部分割线
            Panel line = new Panel { Dock = DockStyle.Bottom, Height = 1, BackColor = Color.LightGray };
            pnlNavBar.Controls.Add(line);

            // Logo/标题
            Label lblLogo = new Label
            {
                Text = "新印智能生产系统",
                Font = new Font("微软雅黑", 16, FontStyle.Bold),
                ForeColor = Color.FromArgb(64, 64, 64),
                AutoSize = true,
                Location = new Point(20, 15)
            };
            pnlNavBar.Controls.Add(lblLogo);

            // 导航按钮样式方法
            Button CreateNavBtn(string text, int x)
            {
                return new Button
                {
                    Text = text,
                    Font = new Font("微软雅黑", 11),
                    ForeColor = Color.DimGray,
                    BackColor = Color.Transparent,
                    FlatStyle = FlatStyle.Flat,
                    // 增加鼠标悬停和按下的背景色，防止纯白看不清反馈
                    FlatAppearance = {
                        BorderSize = 0,
                        MouseOverBackColor = Color.FromArgb(240, 248, 255), // 浅蓝悬停
                        CheckedBackColor = Color.Transparent,
                        MouseDownBackColor = Color.FromArgb(225, 240, 255) // 按下颜色
                    },
                    Size = new Size(120, 58), // 高度略小于 NavBar，留出指示条空间
                    Location = new Point(x, 0),
                    Cursor = Cursors.Hand
                };
            }

            btnNavProduction = CreateNavBtn("订单生产", 250);
            btnNavDevice = CreateNavBtn("设备管理", 380);

            int settingsBtnWidth = 130;
            int settingsBtnX = pnlNavBar.Width - settingsBtnWidth - 20;
            btnNavSettings = CreateNavBtn("⚙ 系统设置", settingsBtnX);
            btnNavSettings.Width = settingsBtnWidth;
            btnNavSettings.Anchor = AnchorStyles.Top | AnchorStyles.Right; // 锚定右侧

            // 指示条 (选中时显示在按钮下方)
            pnlNavIndicator = new Panel { Height = 3, Width = 80, BackColor = COLOR_PRIMARY, Top = 56 };

            // 绑定事件
            btnNavProduction.Click += (s, e) => SwitchTab(0, btnNavProduction);
            btnNavDevice.Click += (s, e) => SwitchTab(1, btnNavDevice);
            //设置按钮点击事件
            btnNavSettings.Click += BtnNavSettings_Click;

            // 初始化设置菜单
            cmsSettings = new ContextMenuStrip();
            var tsmiDownloadPath = new ToolStripMenuItem("自动下载保存路径");
            tsmiDownloadPath.Click += TsmiDownloadPath_Click; // 绑定路径修改事件
            cmsSettings.Items.Add(tsmiDownloadPath);
            //打印机错误忽略设置菜单
            var ignoredErrorSetting = new ToolStripMenuItem("系统参数设置");
            ignoredErrorSetting.Click += IgnoredErrorSetting_Click;
            cmsSettings.Items.Add(ignoredErrorSetting);

            pnlNavBar.Controls.Add(pnlNavIndicator);
            pnlNavBar.Controls.Add(btnNavProduction);
            pnlNavBar.Controls.Add(btnNavDevice);
            pnlNavBar.Controls.Add(btnNavSettings);

            // 默认选中第一个
            SwitchTab(0, btnNavProduction);
        }

        /// <summary>
        /// 打印机状态忽略设置
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void IgnoredErrorSetting_Click(object sender, EventArgs e)
        {
            new SystemSettingsForm().ShowDialog();
        }

        /// <summary>
        /// 设置按钮逻辑
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void BtnNavSettings_Click(object sender, EventArgs e)
        {
            // 在按钮下方显示菜单
            cmsSettings.Show(btnNavSettings, new Point(0, btnNavSettings.Height));
        }

        /// <summary>
        /// 菜单项点击逻辑：修改保存路径
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void TsmiDownloadPath_Click(object sender, EventArgs e)
        {
            using (FolderBrowserDialog fbd = new FolderBrowserDialog())
            {
                fbd.Description = $"当前保存路径：\n{_downloadPath}\n\n请选择新的订单文件自动下载保存文件夹：";
                fbd.SelectedPath = _downloadPath;

                if (fbd.ShowDialog() == DialogResult.OK)
                {
                    _downloadPath = fbd.SelectedPath;
                    SaveConfig(); // 保存配置
                    MessageBox.Show("设置已保存！\n以后订单文件将自动下载到：" + _downloadPath, "设置成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
        }


        private void InitStatusBar()
        {
            statusStrip = new StatusStrip { BackColor = Color.WhiteSmoke, Padding = new Padding(10, 5, 10, 5) };
            string currentUserName = ApiService.CurrentUser?.UserName ?? "未登录";
            lblUser = new ToolStripStatusLabel { Text = $"👤 {currentUserName}    ", ForeColor = Color.DimGray, BorderSides = ToolStripStatusLabelBorderSides.Right };
            lblUser.Font = new Font("Segoe UI Emoji", 9);

            // lblRunStatus = new ToolStripStatusLabel { Text = "⚫ 接单中    ", ForeColor = Color.SeaGreen, BorderSides = ToolStripStatusLabelBorderSides.Right };

            lblRunStatus = new ToolStripStatusLabel { Text = "🛑 已停止    ", ForeColor = Color.Red, BorderSides = ToolStripStatusLabelBorderSides.Right };

            lblRunStatus.Font = new Font("Segoe UI Emoji", 9);
            lblPrintedCount = new ToolStripStatusLabel { Text = "已打印: 0 单    " };
            lblPendingCount = new ToolStripStatusLabel { Text = "待打印: 0 单" };
            lblStatus = new ToolStripStatusLabel { Text = "" };
            statusStrip.Items.AddRange(new ToolStripItem[] { lblUser, lblRunStatus, lblPrintedCount, lblPendingCount, lblStatus });
        }

        // 切换 Tab 的视觉逻辑
        private void SwitchTab(int index, Button activeBtn)
        {
            //tabControl.SelectedIndex = index;

            //// 重置样式
            //btnNavProduction.Font = new Font("微软雅黑", 11, FontStyle.Regular);
            //btnNavProduction.ForeColor = Color.DimGray;
            //btnNavDevice.Font = new Font("微软雅黑", 11, FontStyle.Regular);
            //btnNavDevice.ForeColor = Color.DimGray;

            //// 激活样式
            //activeBtn.Font = new Font("微软雅黑", 11, FontStyle.Bold);
            //activeBtn.ForeColor = COLOR_PRIMARY;

            //// 移动指示条
            //pnlNavIndicator.Location = new Point(activeBtn.Left + (activeBtn.Width - pnlNavIndicator.Width) / 2, 56);

            if (tabControl != null) tabControl.SelectedIndex = index;

            if (btnNavProduction != null)
            {
                btnNavProduction.Font = new Font("微软雅黑", 11, FontStyle.Regular);
                btnNavProduction.ForeColor = Color.DimGray;
            }
            if (btnNavDevice != null)
            {
                btnNavDevice.Font = new Font("微软雅黑", 11, FontStyle.Regular);
                btnNavDevice.ForeColor = Color.DimGray;
            }

            // 设置按钮永远不高亮指示条（因为它不是 Tab），或者给它特殊处理
            if (activeBtn != null && activeBtn != btnNavSettings)
            {
                activeBtn.Font = new Font("微软雅黑", 11, FontStyle.Bold);
                activeBtn.ForeColor = COLOR_PRIMARY;

                if (pnlNavIndicator != null)
                {
                    pnlNavIndicator.Visible = true;
                    pnlNavIndicator.Location = new Point(activeBtn.Left + (activeBtn.Width - pnlNavIndicator.Width) / 2, 56);
                }
            }
            else if (activeBtn == btnNavSettings)
            {
                // 如果点击了设置，不改变 Tab 选中状态
            }
        }

        /// <summary>
        /// 初始化订单生产页 (重构：使用嵌套 TabControl 分离待生产和已完成)
        /// </summary>
        private void InitProductionTab()
        {
            // [新增] 创建嵌套的 TabControl
            tabInnerOrders = new TabControl
            {
                Dock = DockStyle.Fill,
                Padding = new Point(10, 6), // 增加 Tab 标签的内边距
                Font = new Font("微软雅黑", 10, FontStyle.Regular)
            };

            // 创建两个子页面
            tpPending = new TabPage("📋 待生产任务");
            tpPending.BackColor = Color.White;
            tpPending.Padding = new Padding(0);

            tpPrinted = new TabPage("✅ 今日已完成");
            tpPrinted.BackColor = Color.White;
            tpPrinted.Padding = new Padding(0);

            tabInnerOrders.TabPages.Add(tpPending);
            tabInnerOrders.TabPages.Add(tpPrinted);

            // 绑定 Tab 切换事件，以便懒加载已完成订单
            tabInnerOrders.SelectedIndexChanged += async (s, e) =>
            {
                if (tabInnerOrders.SelectedTab == tpPrinted)
                {
                    await LoadPrintedOrders();
                }
            };

            // 将 TabControl 添加到主 TabPage
            tabProduction.Controls.Add(tabInnerOrders);

            // =========================================================
            // 1. 初始化【待生产任务】页面 (原逻辑)
            // =========================================================

            // 搜索面板
            Panel pnlSearch = new Panel { Dock = DockStyle.Top, Height = 70, BackColor = Color.White, Padding = new Padding(20) };
            pnlSearch.Paint += (s, e) => ControlPaint.DrawBorder(e.Graphics, pnlSearch.ClientRectangle,
                Color.Transparent, 0, ButtonBorderStyle.None, Color.Transparent, 0, ButtonBorderStyle.None,
                Color.Transparent, 0, ButtonBorderStyle.None, Color.WhiteSmoke, 1, ButtonBorderStyle.Solid);

            Label lblOrderNo = new Label { Text = "订单编号:", Location = new Point(20, 25), AutoSize = true, Font = new Font("微软雅黑", 9) };
            txtSearchOrderNo = new TextBox { Location = new Point(85, 22), Width = 160, Font = new Font("微软雅黑", 9) };

            Label lblTime = new Label { Text = "时间段:", Location = new Point(270, 25), AutoSize = true, Font = new Font("微软雅黑", 9) };
            dtpStart = new DateTimePicker
            {
                Text = $"{DateTime.Now.AddMonths(-3).Date.ToString("yyyy-MM-dd HH:mm")}",
                Location = new Point(320, 22),
                Width = 160,
                Format = DateTimePickerFormat.Custom,
                CustomFormat = "yyyy-MM-dd HH:mm",
                Font = new Font("微软雅黑", 9)
            };
            Label lblTo = new Label { Text = "-", Location = new Point(455, 25), AutoSize = true };
            dtpEnd = new DateTimePicker
            {
                Text = $"{DateTime.Now.ToString("yyyy-MM-dd HH:mm")}",
                Location = new Point(505, 22),
                Width = 160,
                Format = DateTimePickerFormat.Custom,
                CustomFormat = "yyyy-MM-dd HH:mm",
                Font = new Font("微软雅黑", 9)
            };

            btnQuery = new Button
            {
                Text = "查询",
                Location = new Point(680, 19),
                Width = 80,
                Height = 32,
                BackColor = COLOR_PRIMARY,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("微软雅黑", 9),
                Cursor = Cursors.Hand
            };
            btnQuery.FlatAppearance.BorderSize = 0;
            btnQuery.Click += BtnQuery_Click;

            Label lblSwitch = new Label { Text = "接单状态", Location = new Point(800, 25), AutoSize = true, Font = new Font("微软雅黑", 9, FontStyle.Bold) };
            chkAutoReceive = new ToggleSwitch { Location = new Point(865, 20), Size = new Size(50, 26), Checked = false, Cursor = Cursors.Hand };
            chkAutoReceive.CheckedChanged += ChkAutoReceive_CheckedChanged;

            pnlSearch.Controls.AddRange(new Control[] { lblOrderNo, txtSearchOrderNo, lblTime, dtpStart, lblTo, dtpEnd, btnQuery, lblSwitch, chkAutoReceive });

            // 待生产表格
            dgvOrders = new DataGridView
            {
                Dock = DockStyle.Fill,
                BackgroundColor = Color.White,
                BorderStyle = BorderStyle.None,
                AutoGenerateColumns = false,
                AllowUserToAddRows = false,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                ReadOnly = true,
                EnableHeadersVisualStyles = false
            };
            StyleDataGridView(dgvOrders);

            dgvOrders.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "序号", DataPropertyName = "Index", Width = 60 });
            dgvOrders.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "订单编号", DataPropertyName = "OrderId", Width = 160 });
            dgvOrders.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "订单状态", DataPropertyName = "orderStateStr", Width = 100 });
            dgvOrders.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "下单时间", DataPropertyName = "CreateTime", Width = 150 });
            dgvOrders.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "下载状态", DataPropertyName = "DownloadStatusStr", Width = 100 });
            dgvOrders.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "备注", DataPropertyName = "CustomerRemark", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
            dgvOrders.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "分配打印机", DataPropertyName = "PrinterName", Width = 120 });
            dgvOrders.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "实际打印张数", DataPropertyName = "ActualPages", Width = 120 });

            var colDetails = new DataGridViewTextBoxColumn { Name = "ActionDetails", HeaderText = "操作", Width = 70 };
            var colSource = new DataGridViewTextBoxColumn { Name = "ActionSource", HeaderText = "", Width = 80 };
            dgvOrders.Columns.Add(colDetails);
            dgvOrders.Columns.Add(colSource);

            dgvOrders.CellClick += DgvOrders_CellClick;
            dgvOrders.CellDoubleClick += DgvOrders_CellDoubleClick;
            dgvOrders.CellFormatting += DgvOrders_CellFormatting;
            dgvOrders.CellMouseEnter += DgvOrders_CellMouseEnter;
            dgvOrders.CellMouseLeave += DgvOrders_CellMouseLeave;

            Panel pnlGridWrapper = new Panel { Dock = DockStyle.Fill, Padding = new Padding(20) };
            pnlGridWrapper.Controls.Add(dgvOrders);

            tpPending.Controls.Add(pnlGridWrapper);
            tpPending.Controls.Add(pnlSearch);

            // =========================================================
            // 2. 初始化【今日已完成】页面 (新增逻辑)
            // =========================================================

            // 顶部简单工具栏 (刷新按钮 + 统计)
            Panel pnlPrintedHeader = new Panel { Dock = DockStyle.Top, Height = 50, BackColor = Color.White, Padding = new Padding(20, 10, 20, 10) };

            btnRefreshPrinted = new Button
            {
                Text = "🔄 刷新列表",
                Width = 100,
                Dock = DockStyle.Right,
                BackColor = Color.WhiteSmoke,
                FlatStyle = FlatStyle.Flat,
                ForeColor = Color.DimGray,
                Cursor = Cursors.Hand
            };
            btnRefreshPrinted.FlatAppearance.BorderSize = 1;
            btnRefreshPrinted.FlatAppearance.BorderColor = Color.LightGray;
            btnRefreshPrinted.Click += async (s, e) => await LoadPrintedOrders();

            lblPrintedSummary = new Label
            {
                Text = $"📅 今日已完成订单 (日期: {DateTime.Now:yyyy-MM-dd})",
                Dock = DockStyle.Left,
                AutoSize = true,
                TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("微软雅黑", 10, FontStyle.Bold),
                ForeColor = Color.SeaGreen
            };

            pnlPrintedHeader.Controls.Add(lblPrintedSummary);
            pnlPrintedHeader.Controls.Add(btnRefreshPrinted);

            // 已完成表格 (结构类似，复用样式)
            dgvPrintedOrders = new DataGridView
            {
                Dock = DockStyle.Fill,
                BackgroundColor = Color.White,
                BorderStyle = BorderStyle.None,
                AutoGenerateColumns = false,
                AllowUserToAddRows = false,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                ReadOnly = true,
                EnableHeadersVisualStyles = false
            };
            StyleDataGridView(dgvPrintedOrders);

            // 稍微不同的列定义 (去掉下载状态，因为肯定已下载；加上“完成时间”如果API有的话，暂时用下单时间)
            dgvPrintedOrders.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "序号", DataPropertyName = "Index", Width = 60 });
            dgvPrintedOrders.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "订单编号", DataPropertyName = "OrderId", Width = 160 });
            dgvPrintedOrders.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "订单状态", DataPropertyName = "orderStateStr", Width = 80 }); // 肯定是"已完成"
            dgvPrintedOrders.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "下单时间", DataPropertyName = "CreateTime", Width = 150 });
            dgvPrintedOrders.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "下载状态", DataPropertyName = "DownloadStatusStr", Width = 100 });
            dgvPrintedOrders.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "备注", DataPropertyName = "CustomerRemark", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
            dgvPrintedOrders.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "打印设备", DataPropertyName = "PrinterName", Width = 120 });
            dgvPrintedOrders.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "共印张数", DataPropertyName = "ActualPages", Width = 100 });

            // 操作列 (复用)
            var colPDetails = new DataGridViewTextBoxColumn { Name = "ActionDetails", HeaderText = "操作", Width = 70 };
            var colPSource = new DataGridViewTextBoxColumn { Name = "ActionSource", HeaderText = "", Width = 80 };
            dgvPrintedOrders.Columns.Add(colPDetails);
            dgvPrintedOrders.Columns.Add(colPSource);

            // 绑定事件 (大部分复用 DgvOrders 的逻辑)
            dgvPrintedOrders.CellClick += DgvOrders_CellClick; // 复用点击逻辑(查看详情/打开文件夹)
            dgvPrintedOrders.CellDoubleClick += DgvOrders_CellDoubleClick; // 复用双击复制
            dgvPrintedOrders.CellFormatting += DgvOrders_CellFormatting; // 复用样式
            dgvPrintedOrders.CellMouseEnter += DgvOrders_CellMouseEnter;
            dgvPrintedOrders.CellMouseLeave += DgvOrders_CellMouseLeave;

            Panel pnlPrintedWrapper = new Panel { Dock = DockStyle.Fill, Padding = new Padding(20) };
            pnlPrintedWrapper.Controls.Add(dgvPrintedOrders);

            tpPrinted.Controls.Add(pnlPrintedWrapper);
            tpPrinted.Controls.Add(pnlPrintedHeader);
        }

        /// <summary>
        /// 加载今日已打印订单
        /// </summary>
        private async Task LoadPrintedOrders()
        {
            if (_historyService == null) return;

            try
            {
                btnRefreshPrinted.Enabled = false;
                btnRefreshPrinted.Text = "加载中...";

                // [核心修改] 优先读取本地 JSON 历史记录
                // 使用 Task.Run 避免文件 IO 阻塞 UI 线程
                var localHistory = await Task.Run(() => _historyService.LoadTodayHistory());

                if (localHistory != null && localHistory.Count > 0)
                {
                    // 3. 获取数据并倒序排列 (确保最近完成的在最前，虽然保存时已经是倒序，再次确保)
                    printedList = localHistory.OrderByDescending(o => o.CreateTime).ToList();

                    // 4. 重置序号 (可选)
                    int index = 1;
                    foreach (var item in printedList) item.Index = index++;

                    // 5. 绑定
                    dgvPrintedOrders.DataSource = null;
                    dgvPrintedOrders.DataSource = printedList;

                    // 6. 更新统计标签
                    lblPrintedSummary.Text = $"📅 今日已完成订单 (本地记录: {DateTime.Now:yyyy-MM-dd})  共 {printedList.Count} 单";
                }
                else
                {
                    // 如果本地没有记录
                    dgvPrintedOrders.DataSource = null;
                    lblPrintedSummary.Text = $"📅 今日已完成订单 (本地记录: {DateTime.Now:yyyy-MM-dd})  暂无记录";
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"加载已完成订单异常: {ex.Message}");
                MessageBox.Show($"加载历史记录失败: {ex.Message}");
            }
            finally
            {
                btnRefreshPrinted.Enabled = true;
                btnRefreshPrinted.Text = "🔄 刷新列表";
            }
        }

        /// <summary>
        /// 双击复制订单号并自动查询
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void DgvOrders_CellDoubleClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0) return;

            // 判断是否是“订单编号”列 (DataPropertyName = "OrderId")
            if (dgvOrders.Columns[e.ColumnIndex].DataPropertyName == "OrderId")
            {
                var order = dgvOrders.Rows[e.RowIndex].DataBoundItem as PrintOrder;
                if (order != null && !string.IsNullOrEmpty(order.OrderId))
                {
                    try
                    {
                        Clipboard.SetText(order.OrderId);
                    }
                    catch { /* 忽略剪贴板占用错误 */ }

                    // 填充查询框
                    txtSearchOrderNo.Text = order.OrderId;

                    // 触发查询逻辑
                    // BtnQuery_Click(null, null);

                    // 友好提示
                    MessageBox.Show($"订单号 [{order.OrderId}] 已复制到剪贴板。", "快捷操作", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
        }

        /// <summary>
        /// 控制单元格样式：选中变白，未选中变蓝
        /// </summary>
        private void DgvOrders_CellFormatting(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0) return;

            var dgv = sender as DataGridView;
            var colName = dgv.Columns[e.ColumnIndex].Name;
            var row = dgv.Rows[e.RowIndex];
            bool isSelected = row.Selected;

            // 1. 处理“操作”列的显示文字和颜色
            if (colName == "ActionDetails" || colName == "ActionSource")
            {
                // 设置显示文字
                e.Value = (colName == "ActionDetails") ? "详情" : "源文件";

                // 设置下划线字体
                e.CellStyle.Font = new Font("微软雅黑", 9, FontStyle.Underline);

                // [核心] 颜色逻辑
                if (isSelected)
                {
                    // 选中时：背景是深蓝，文字设为白色
                    e.CellStyle.ForeColor = Color.White;
                    e.CellStyle.SelectionForeColor = Color.White;
                }
                else
                {
                    // 未选中时：背景是白，文字设为主题蓝
                    e.CellStyle.ForeColor = COLOR_PRIMARY;
                    e.CellStyle.SelectionForeColor = COLOR_PRIMARY;
                }
            }
        }

        private void DgvOrders_CellMouseEnter(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex >= 0)
            {
                string colName = dgvOrders.Columns[e.ColumnIndex].Name;
                if (colName == "ActionDetails" || colName == "ActionSource")
                {
                    dgvOrders.Cursor = Cursors.Hand;
                }
            }
        }

        private void DgvOrders_CellMouseLeave(object sender, DataGridViewCellEventArgs e)
        {
            dgvOrders.Cursor = Cursors.Default;
        }

        /// <summary>
        /// DataGridView 样式设置助手
        /// </summary>
        private void StyleDataGridView(DataGridView dgv)
        {
            dgv.RowTemplate.Height = 40; // 增加行高，呼吸感更强
            dgv.ColumnHeadersHeight = 45;
            dgv.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;

            // 表头样式
            dgv.ColumnHeadersDefaultCellStyle.BackColor = COLOR_GRID_HEADER;
            dgv.ColumnHeadersDefaultCellStyle.ForeColor = Color.FromArgb(100, 100, 100);
            dgv.ColumnHeadersDefaultCellStyle.Font = new Font("微软雅黑", 10, FontStyle.Bold);
            dgv.ColumnHeadersDefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;

            // 单元格样式
            dgv.DefaultCellStyle.Font = new Font("微软雅黑", 9);
            dgv.DefaultCellStyle.ForeColor = Color.FromArgb(50, 50, 50);
            dgv.DefaultCellStyle.SelectionBackColor = Color.FromArgb(22, 155, 213); // 主题蓝
            dgv.DefaultCellStyle.SelectionForeColor = Color.White; // 选中文字变白
            dgv.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;

            dgv.GridColor = Color.WhiteSmoke; // 网格线变淡
            dgv.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal; // 仅显示横线
        }

        // 查询按钮点击事件
        private async void BtnQuery_Click(object sender, EventArgs e)
        {
            await LoadOrdersFromCloud();
        }


        /// <summary>
        /// 初始化设备管理页 (流式布局 + 自动居中算法 + 图例)
        /// </summary>
        private void InitDeviceTab()
        {
            // 1. 顶部面板
            Panel pnlHeader = new Panel { Dock = DockStyle.Top, Height = 80, BackColor = COLOR_BG, Padding = new Padding(0, 10, 0, 0) };

            lblDeviceSummary = new Label { Text = "加载中...", AutoSize = true, Font = new Font("微软雅黑", 11, FontStyle.Bold), ForeColor = Color.FromArgb(64, 64, 64) };
            flpLegend = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, BackColor = Color.Transparent };
            flpLegend.Controls.Add(CreateLegendItem(Color.LimeGreen, "闲置"));
            flpLegend.Controls.Add(CreateLegendItem(Color.Gray, "禁用"));
            flpLegend.Controls.Add(CreateLegendItem(Color.DodgerBlue, "工作中"));
            flpLegend.Controls.Add(CreateLegendItem(Color.Red, "故障"));

            pnlHeader.Controls.Add(lblDeviceSummary);
            pnlHeader.Controls.Add(flpLegend);
            pnlHeader.SizeChanged += (s, e) => CenterHeaderItems();

            // 2. 底部按钮
            Panel pnlBottom = new Panel { Dock = DockStyle.Bottom, Height = 70, BackColor = COLOR_BG };
            btnManageBottom = new Button
            {
                Text = "管理设备",
                Size = new Size(140, 40),
                BackColor = COLOR_PRIMARY,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("微软雅黑", 10),
                Cursor = Cursors.Hand
            };
            btnManageBottom.FlatAppearance.BorderSize = 0;
            btnManageBottom.Click += BtnManageDevices_Click;
            pnlBottom.Controls.Add(btnManageBottom);
            pnlBottom.SizeChanged += (s, e) =>
            {
                btnManageBottom.Location = new Point((pnlBottom.Width - btnManageBottom.Width) / 2, 15);
            };

            // 3. 卡片容器
            flpDeviceContainer = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                Padding = new Padding(20, 20, 0, 0)
            };
            flpDeviceContainer.SizeChanged += (s, e) => RecalculateCardLayout();

            tabDevice.Controls.AddRange(new Control[] { flpDeviceContainer, pnlHeader, pnlBottom });
        }

        /// <summary>
        /// 创建图例项
        /// </summary>
        private Control CreateLegendItem(Color color, string text)
        {
            Panel p = new Panel { AutoSize = true, Padding = new Padding(0, 0, 20, 0) }; // 右边距

            Label lblDot = new Label { Text = "⚫", ForeColor = color, AutoSize = true, Font = new Font("微软雅黑", 10), Location = new Point(0, 0) };
            lblDot.Font = new Font("Segoe UI Emoji", 7);
            Label lblText = new Label { Text = text, AutoSize = true, Font = new Font("微软雅黑", 9), Location = new Point(20, 2) };

            p.Controls.Add(lblDot);
            p.Controls.Add(lblText);
            return p;
        }

        /// <summary>
        /// 统一头部居中逻辑
        /// </summary>
        private void CenterHeaderItems()
        {
            if (lblDeviceSummary.Parent != null)
            {
                var pnl = lblDeviceSummary.Parent;
                lblDeviceSummary.Location = new Point((pnl.Width - lblDeviceSummary.Width) / 2, 10);
                flpLegend.Location = new Point((pnl.Width - flpLegend.Width) / 2, 40);
            }
        }

        private void RecalculateCardLayout()
        {
            if (flpDeviceContainer.Width == 0) return;
            int availableWidth = flpDeviceContainer.ClientSize.Width;
            int maxColumns = Math.Max(1, availableWidth / ITEM_FULL_WIDTH);
            int contentWidth = maxColumns * ITEM_FULL_WIDTH;
            int leftPadding = (availableWidth - contentWidth) / 2;
            if (leftPadding < 20) leftPadding = 20;

            if (flpDeviceContainer.Padding.Left != leftPadding)
            {
                flpDeviceContainer.Padding = new Padding(leftPadding, 20, 0, 0);
            }
        }

        // --- 事件处理 ---
        private async void ChkAutoReceive_CheckedChanged(object sender, EventArgs e)
        {
            lblRunStatus.Font = new Font("Segoe UI Emoji", 9);
            if (chkAutoReceive.Checked)
            {
                _orderPollingTimer.Start(); // 启动定时器
                                            // _ = ProcessAutoDownloads(); // 立即执行一次
                                            // [核心规则] 2. 自动打印/接单规则
                                            // 校验：当前未打印总张数 * 1.6 > 已启用打印机(3000张/小时)

                // 1. 获取未打印订单总张数
                long totalUnprintedPages = orderList
                    .Where(o => o.OrderState != 2) // 未完成
                    .Sum(o => o.TotalPages - o.ActualPagesValue);

                // 2. 获取已启用打印机数量
                int enabledPrinters = deviceList.Count(d => d.IsManaged && !d.IsDisabled);

                // 3. 计算阈值产能
                double requiredCapacity = totalUnprintedPages * 1.6;
                double currentCapacity = enabledPrinters * MAX_PRINTER_CAPACITY_PER_HOUR;

                // 4. 判断是否超负荷
                if (requiredCapacity > currentCapacity)
                {
                    // 特殊情况：如果设备已满配，则强制开启
                    if (enabledPrinters >= MAX_DEVICE_LIMIT)
                    {
                        lblRunStatus.Text = "● 接单中 (满负荷) ";
                        lblRunStatus.ForeColor = Color.Orange;
                        _ = ProcessAutoDownloads();
                    }
                    else
                    {
                        // 计算需要多少台
                        int neededPrinters = (int)Math.Ceiling(requiredCapacity / MAX_PRINTER_CAPACITY_PER_HOUR);

                        // 阻止开启
                        chkAutoReceive.Checked = false; // 自动弹回
                        MessageBox.Show($"订单单量较大，当前产能不足！\n\n积压页数：{totalUnprintedPages}\n需产能：{requiredCapacity}\n当前产能：{currentCapacity}\n\n请至少启用 [{neededPrinters}] 台打印机。", "产能预警", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }
                }
                else
                {

                    lblRunStatus.Text = "⚫ 接单中    ";
                    lblRunStatus.ForeColor = Color.Green;
                    //开启接单时，触发自动下载
                    await ProcessAutoDownloads();
                }
            }
            else
            {
                lblRunStatus.Text = "🛑 已停止    ";
                lblRunStatus.ForeColor = Color.Red;
                _orderPollingTimer.Stop(); // 停止定时器
            }
        }

        private void DgvOrders_CellClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0) return;

            var dgv = sender as DataGridView;
            if (dgv == null) return;

            var order = dgv.Rows[e.RowIndex].DataBoundItem as PrintOrder;
            if (order == null) return;

            // 根据列名判断点击
            if (dgvOrders.Columns[e.ColumnIndex].Name == "ActionDetails")
            {
                new OrderDetailForm(order).ShowDialog();
            }
            else if (dgvOrders.Columns[e.ColumnIndex].Name == "ActionSource")
            {
                OpenOrderFolder(order);
            }
        }

        // 打开文件夹逻辑
        private void OpenOrderFolder(PrintOrder order)
        {
            string targetPath = order.SourceFilePath;

            // 1. 如果 SourceFilePath 为空，尝试根据规则推算路径
            if (string.IsNullOrEmpty(targetPath))
            {
                DateTime folderDate = order.CreateTime == DateTime.MinValue ? DateTime.Now : order.CreateTime;
                targetPath = Path.Combine(_downloadPath, folderDate.ToString("yyyy-MM-dd"), order.OrderId);
            }

            // 2. 检查目录是否存在
            if (Directory.Exists(targetPath))
            {
                try
                {
                    // 打开文件夹
                    Process.Start("explorer.exe", $"\"{targetPath}\"");
                }
                catch (Exception ex)
                {
                    MessageBox.Show("无法打开文件夹：" + ex.Message);
                }
            }
            else
            {
                // 3. 如果目录不存在，给出友好提示，并提供打开根目录的选项
                string msg = "本地源文件目录尚未创建或已被删除。";
                if (chkAutoReceive.Checked && order.DownLoadStatus != "已下载")
                    msg += "\n文件正在下载队列中，请稍后...";
                else if (!chkAutoReceive.Checked && order.DownLoadStatus != "已下载")
                    msg += "\n请开启「接单状态」以自动下载文件。";

                if (MessageBox.Show($"{msg}\n\n是否打开下载根目录？", "提示", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                {
                    if (Directory.Exists(_downloadPath))
                        Process.Start("explorer.exe", $"\"{_downloadPath}\"");
                }
            }
        }

        private void BtnManageDevices_Click(object sender, EventArgs e)
        {
            // 使用 lambda 表达式传递保存逻辑
            DeviceSetupForm setupForm = new DeviceSetupForm(deviceList, () =>
            {
                // 保存到本地
                _storageService.Save(deviceList);
                // 刷新界面统计
                RefreshDeviceListDisplay();
                UpdateMonitorTargets(); // 更新监控
            });
            setupForm.ShowDialog();
            // 窗体关闭后再刷新一次（双重保险）
            RefreshDeviceListDisplay();
            UpdateMonitorTargets(); // 再次更新
        }

        // --- 数据加载 ---

        /// <summary>
        /// 仅更新统计数据，不重建控件
        /// </summary>
        private void UpdateDeviceSummary()
        {
            int fault = 0, disabled = 0, total = deviceList.Count(d => d.IsManaged);
            foreach (var device in deviceList)
            {
                if (!device.IsManaged) continue;
                if (device.IsDisabled) disabled++;
                if (device.Status == "故障" && !device.IsDisabled) fault++;
            }

            lblDeviceSummary.Text = $"满配: {MAX_DEVICE_LIMIT}台 / 已添加: {total}台        故障: {fault}台  可禁用 {total - disabled} ({disabled}已禁用)";
            CenterHeaderItems();
        }

        /// <summary>
        /// 重建所有卡片 (仅在初次加载或管理设备后调用)
        /// </summary>
        //private void RefreshDeviceListDisplay()
        //{
        //    flpDeviceContainer.SuspendLayout(); //挂起布局，避免闪烁
        //    flpDeviceContainer.Controls.Clear();
        //    int fault = 0, disabled = 0, total = deviceList.Count(d => d.IsManaged);

        //    foreach (var device in deviceList)
        //    {
        //        if (!device.IsManaged) continue;

        //        var card = new PrinterCardControl(device);
        //        card.Margin = new Padding(0, 0, 30, 30);

        //        // 状态切换时，只更新统计，不重建列表！
        //        // 卡片状态变化（如点击禁用）时，也要保存到本地
        //        card.StatusToggled += (s, e) =>
        //        {
        //            UpdateDeviceSummary();
        //            _storageService.Save(deviceList); // 实时保存
        //        };

        //        flpDeviceContainer.Controls.Add(card);
        //    }

        //    flpDeviceContainer.ResumeLayout(); // 恢复布局

        //    // 更新一次统计
        //    UpdateDeviceSummary();
        //    RecalculateCardLayout();
        //}

        private void RefreshDeviceListDisplay()
        {
            // 筛选需要显示的已管理设备
            var managedDevices = deviceList.Where(d => d.IsManaged).ToList();

            // 1. 如果数量不一致，说明有添加/删除，必须重建
            if (flpDeviceContainer.Controls.Count != managedDevices.Count)
            {
                RebuildDeviceList(managedDevices);
            }
            else
            {
                // 2. 如果数量一致，复用现有控件，只更新数据
                for (int i = 0; i < managedDevices.Count; i++)
                {
                    var card = flpDeviceContainer.Controls[i] as PrinterCardControl;
                    if (card != null)
                    {
                        card.RefreshData();
                    }
                }
            }

            UpdateDeviceSummary();
        }

        // 辅助方法：彻底重建列表 (仅在初始化或增删设备时调用)
        private void RebuildDeviceList(List<PrinterDevice> devices)
        {
            flpDeviceContainer.SuspendLayout();
            flpDeviceContainer.Controls.Clear();

            foreach (var device in devices)
            {
                var card = new PrinterCardControl(device);
                card.Margin = new Padding(0, 0, 30, 30);

                // 绑定事件：卡片内部状态变化时（如禁用），触发保存和统计更新
                card.StatusToggled += (s, e) =>
                {
                    UpdateDeviceSummary();
                    _storageService.Save(deviceList);
                };

                flpDeviceContainer.Controls.Add(card);
            }

            flpDeviceContainer.ResumeLayout();
            RecalculateCardLayout();
        }

        /// <summary>
        /// 从云平台加载订单数据 (核心逻辑更新)
        /// </summary>
        private async Task LoadOrdersFromCloud(bool isSilent = false)
        {
            if (_isPolling) return;
            _isPolling = true;
            Logger.Info($"开始加载订单数据 (模式: {(_useLocalTestOrders ? "本地测试" : "云端API")})");

            // 显示加载状态
            if (lblStatus != null)
            {
                lblStatus.Text = _useLocalTestOrders ? "正在读取本地测试数据..." : "正在同步云端订单...";
                lblStatus.ForeColor = _useLocalTestOrders ? Color.OrangeRed : Color.Black; // 测试模式变色提示
            }

            try
            {
                // 1. 获取源数据 (根据配置决定来源)
                List<PrintOrder> fetchedOrders = null;

                if (_useLocalTestOrders)
                {
                    // === 读取本地测试数据 ===
                    fetchedOrders = await Task.Run(() => LoadOrdersFromLocalJson());
                }
                else
                {
                    // === 读取云端 API 数据 ===
                    if (_apiService == null) throw new Exception("_apiService 未初始化");

                    string statusFilter = "待接单";
                    DateTime start = DateTime.Now, end = DateTime.Now;
                    if (!string.IsNullOrWhiteSpace(dtpStart?.Text)) DateTime.TryParse(dtpStart.Text, out start);
                    if (!string.IsNullOrWhiteSpace(dtpEnd?.Text)) DateTime.TryParse(dtpEnd.Text, out end);
                    int[] orderStates = { 0, 1, 9 };

                    var response = await _apiService.GetOrdersAsync(statusFilter, start, end, orderStates);
                    if (response.IsSuccess)
                    {
                        fetchedOrders = response.Data;
                    }
                    else
                    {
                        if (!isSilent) MessageBox.Show($"获取订单失败: {response.Message}");
                    }
                }

                // 2. 统一处理数据 (更新 UI 和 触发自动处理)
                if (fetchedOrders != null)
                {
                    if (lblStatus != null) lblStatus.Text = "";

                    var mergedList = new List<PrintOrder>();

                    lock (_printingOrderIds) // 确保线程安全
                    {
                        foreach (var newOrder in fetchedOrders)
                        {
                            // 尝试查找内存中的旧对象
                            var oldOrder = orderList.FirstOrDefault(o => o.OrderId == newOrder.OrderId);
                            bool keepLocal = false;

                            // [规则 1] 正在打印/下载中 (被锁住) -> 必须保留本地对象 (因为它包含打印进度)
                            if (_printingOrderIds.Contains(newOrder.OrderId))
                            {
                                keepLocal = true;
                            }
                            // [规则 2] 本地已下载完成 -> 即使没锁，也要保留 "已下载" 状态
                            // 防止云端数据滞后导致状态回滚，进而导致无法进入打印队列
                            else if (oldOrder != null && oldOrder.DownLoadStatus == "1" && newOrder.DownLoadStatus != "1")
                            {
                                // 只有当新订单也没完成时才保留，如果新订单已经是"已完成"则不保留
                                if (newOrder.OrderState != 3)
                                {
                                    keepLocal = true;
                                }
                            }

                            if (keepLocal && oldOrder != null)
                            {
                                // 如果使用了新接口获取的数据，可能有些字段(如备注)更新了，可以选择性同步
                                // oldOrder.CustomerRemark = newOrder.CustomerRemark; 
                                mergedList.Add(oldOrder);
                            }
                            else
                            {
                                mergedList.Add(newOrder);
                            }


                            // 检查该订单是否正在本地处理中
                            //if (_printingOrderIds.Contains(newOrder.OrderId))
                            //{
                            //    // 尝试从旧列表中找到那个正在跑进度的对象
                            //    var runningOrder = orderList.FirstOrDefault(o => o.OrderId == newOrder.OrderId);
                            //    if (runningOrder != null)
                            //    {
                            //        // 找到了！保留这个“活”的对象，丢弃云端传来的“死”数据
                            //        mergedList.Add(runningOrder);
                            //        continue;
                            //    }
                            //}
                            //// 没在打印，或者旧列表里没找到，就用云端的新数据
                            //mergedList.Add(newOrder);
                        }
                    }

                    // 更新内存列表
                    orderList = mergedList;

                    // 客户端筛选 (如果界面输入了订单号)
                    string queryOrderNo = txtSearchOrderNo?.Text?.Trim() ?? "";
                    if (!string.IsNullOrEmpty(queryOrderNo))
                    {
                        orderList = orderList.Where(o => o.OrderId != null && o.OrderId.Contains(queryOrderNo)).ToList();
                    }

                    // 确保路径存在
                    foreach (var order in orderList)
                    {
                        EnsureOrderSourcePath(order);
                    }

                    // 重新绑定表格
                    dgvOrders.DataSource = null;
                    dgvOrders.DataSource = orderList;

                    // 更新统计
                    UpdateStatusBarCounts();

                    // 如果开启了自动接单，触发处理逻辑
                    if (chkAutoReceive.Checked)
                    {
                        await ProcessAutoDownloads();
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"加载订单异常: {ex.Message}\r\n{ex.StackTrace}");
                if (!isSilent) MessageBox.Show($"加载异常: {ex.Message}");
            }
            finally
            {
                _isPolling = false;
            }
        }

        /// <summary>
        /// [新增] 读取本地 JSON 测试数据
        /// </summary>
        private List<PrintOrder> LoadOrdersFromLocalJson()
        {
            try
            {
                string filePath = Path.Combine(Application.StartupPath, TEST_DATA_FILE);

                // 如果文件不存在，自动创建一个示例文件方便用户测试
                if (!File.Exists(filePath))
                {
                    var sampleData = new List<PrintOrder>
                    {
                        new PrintOrder
                        {
                            Index = 1, OrderId = "TEST-001", OrderState = 0, CreateTime = DateTime.Now,
                            DownLoadStatus = "未下载", PrinterName = "", CustomerRemark = "这是本地测试订单",
                            Files = new List<OrderFileDetail>
                            {
                                new OrderFileDetail { Id=101, FileName="测试文档A.pdf", FilePath="https://example.com/a.pdf", PrintNum=1, PaperNum=5, BeColour="1", BeDouble="1", Specifications="1" }
                            }
                        }
                    };
                    string json = JsonConvert.SerializeObject(sampleData, Formatting.Indented);
                    File.WriteAllText(filePath, json, Encoding.UTF8);

                    // 提示用户文件已创建
                    this.Invoke((MethodInvoker)delegate
                    {
                        MessageBox.Show($"检测到开启了本地测试模式，但未找到数据文件。\n已自动生成示例文件：\n{filePath}\n\n请修改该文件后重试。", "测试模式提示");
                    });
                    return sampleData;
                }

                // 读取并反序列化
                string content = File.ReadAllText(filePath, Encoding.UTF8);
                var list = JsonConvert.DeserializeObject<List<PrintOrder>>(content);
                return list ?? new List<PrintOrder>();
            }
            catch (Exception ex)
            {
                Logger.Error($"读取本地测试文件失败: {ex.Message}");
                this.Invoke((MethodInvoker)delegate
                {
                    MessageBox.Show($"读取 {TEST_DATA_FILE} 失败:\n{ex.Message}", "测试数据错误", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                });
                return new List<PrintOrder>();
            }
        }

        /// <summary>
        /// 辅助方法：确保 SourceFilePath 有值
        /// </summary>
        /// <param name="order"></param>
        private void EnsureOrderSourcePath(PrintOrder order)
        {
            if (string.IsNullOrEmpty(order.SourceFilePath))
            {
                DateTime folderDate = order.CreateTime == DateTime.MinValue ? DateTime.Now : order.CreateTime;
                string dateFolder = folderDate.ToString("yyyy-MM-dd");
                order.SourceFilePath = Path.Combine(_downloadPath, dateFolder, order.OrderId);
            }
        }


        #region  新下载逻辑
        // =======================================================================
        // [核心重构] 自动下载与分单逻辑：分离下载和打印，实现并行处理
        // =======================================================================

        private async Task ProcessAutoDownloads()
        {
            if (orderList == null || orderList.Count == 0) return;

            var snapshot = orderList.ToList(); // 创建快照，避免多线程集合修改

            // ---------------------------------------------------------
            // 循环 A: 调度下载任务 (只管下载)
            // ---------------------------------------------------------
            var downloadCandidates = snapshot
                .Where(o => o.OrderState != 3 && o.DownLoadStatus != "1")
                .ToList();

            foreach (var order in downloadCandidates)
            {
                // [保险丝 1] 确保单个订单调度异常不会打断整个下载队列
                try
                {
                    // 检查锁：如果正在处理（无论是下载中还是打印中），跳过
                    bool isLocked = false;
                    lock (_printingOrderIds)
                    {
                        if (_printingOrderIds.Contains(order.OrderId)) isLocked = true;
                        else _printingOrderIds.Add(order.OrderId); // 立即占位
                    }
                    if (isLocked) continue;

                    // 启动后台下载任务 (不阻塞主线程，也不阻塞打印循环)
                    // 这里的 Task.Run 内部有 try-catch，非常安全
                    _ = Task.Run(async () => await ProcessSingleDownload(order));
                }
                catch (Exception ex)
                {
                    Logger.Error($"调度下载订单 {order.OrderId} 时发生异常: {ex.Message}");
                    // 发生异常务必释放锁，否则该订单将永久死锁
                    lock (_printingOrderIds) _printingOrderIds.Remove(order.OrderId);
                }
            }

            // ---------------------------------------------------------
            // 循环 B: 调度打印任务 (只管分配和打印)
            // ---------------------------------------------------------
            var printCandidates = snapshot
                .Where(o => o.OrderState != 3 && o.DownLoadStatus == "1")
                .ToList();

            foreach (var order in printCandidates)
            {
                // [保险丝 2] 确保单个订单分配失败不会卡死整个打印队列
                try
                {
                    // 检查锁
                    bool isLocked = false;
                    lock (_printingOrderIds)
                    {
                        if (_printingOrderIds.Contains(order.OrderId)) isLocked = true;
                    }
                    if (isLocked) continue;

                    // 尝试分配打印机 (await 可能会抛异常，所以必须包在 try-catch 里)
                    await ProcessSinglePrintAllocation(order);
                }
                catch (Exception ex)
                {
                    Logger.Error($"调度打印订单 {order.OrderId} 时发生异常: {ex.Message}");
                    // 这里的锁是在 ProcessSinglePrintAllocation 内部加的，如果那里报错，
                    // 只要没有进入 ExecutePrintingTask，锁应该还没加或者已被释放。
                    // 为防万一，再次尝试移除
                    lock (_printingOrderIds) _printingOrderIds.Remove(order.OrderId);
                }
            }
        }

        /// <summary>
        /// 独立的下载任务处理
        /// </summary>
        private async Task ProcessSingleDownload(PrintOrder order)
        {
            try
            {
                // 使用信号量限制最大并发下载数 (例如5个)，避免网络拥堵
                await _downloadSemaphore.WaitAsync();

                Logger.Info($"[并发] 开始下载订单: {order.OrderId}");
                bool success = await _downloadService.DownloadOrderFilesAsync(order, _downloadPath, async (file) =>
                {
                    if (!string.IsNullOrEmpty(file.Id.ToString()) && !file.FileName.Contains("封箱单."))
                        await _apiService.ReportDownloadStatus(order.OrderId, file.Id.ToString());
                });

                if (success)
                {
                    // 下载成功：order.DownLoadStatus 已变为 "1"
                    // 下一次 ProcessAutoDownloads 的“循环 B”会捕捉到它并尝试打印
                    // 此时我们需要【释放锁】，允许它进入打印流程
                    lock (_printingOrderIds) _printingOrderIds.Remove(order.OrderId);

                    // 刷新界面显示下载状态
                    this.Invoke((MethodInvoker)delegate { dgvOrders.Refresh(); });

                    // 激进策略：下载完立刻尝试触发一次打印检查，不用等轮询
                    if (chkAutoReceive.Checked) _ = ProcessAutoDownloads();
                }
                else
                {
                    // 下载失败：释放锁，等待下次轮询重试
                    lock (_printingOrderIds) _printingOrderIds.Remove(order.OrderId);
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"订单{order.OrderId}下载异常: {ex.Message}");
                lock (_printingOrderIds) _printingOrderIds.Remove(order.OrderId);
            }
            finally
            {
                _downloadSemaphore.Release();
            }
        }

        /// <summary>
        /// 独立的打印分配与执行
        /// </summary>
        private async Task ProcessSinglePrintAllocation(PrintOrder order)
        {
            // [关键修复] 加锁！防止多线程同时分配同一台机器
            // 必须使用 WaitAsync，因为 AllocatePrinterForOrder 内部有 await
            await _allocationSemaphore.WaitAsync();

            try
            {
                // 双重检查：等待锁的过程中，可能订单已经被别的线程处理了
                lock (_printingOrderIds)
                {
                    if (_printingOrderIds.Contains(order.OrderId)) return;
                }

                // 尝试分配打印机
                PrinterDevice device = await AllocatePrinterForOrder(order);

                if (device != null)
                {
                    // 分配成功！立即加锁占位
                    lock (_printingOrderIds)
                    {
                        _printingOrderIds.Add(order.OrderId);
                    }

                    Logger.Info($"[调度] 订单{order.OrderId} 成功分配给: {device.EquipmentName}");

                    // 上报状态
                    _ = _apiService.ReportOrderPrintEquipment(order.OrderId, device.Id.ToString());
                    _ = _apiService.ReportOrderStatus(order.OrderId, 1);

                    // 启动打印任务
                    _ = ExecutePrintingTask(order, device);

                    this.Invoke((MethodInvoker)delegate { RefreshDeviceListDisplay(); dgvOrders.Refresh(); });
                }
                else
                {
                    // 没机器可用，或者规则不匹配
                    // Logger.Info($"订单{order.OrderId} 暂无可用设备 (设备忙或规则不符)");
                }
            }
            finally
            {
                _allocationSemaphore.Release(); // 务必释放锁
            }
        }
        #endregion

        /// <summary>
        /// 自动下载逻辑
        /// </summary>
        /// <returns></returns>
        private async Task ProcessAutoDownloads111()
        {
            if (orderList == null || orderList.Count == 0) return;

            bool hasUpdates = false;

            bool isProcessing = false;
            foreach (var order in orderList)
            {
                // 检查是否已在处理中
                //if (_printingOrderIds.Contains(order.OrderId))
                //{
                //    Logger.Info($"订单{order.OrderId}已在处理中，跳过本次分配。");
                //    continue; // 跳过此订单，处理下一个
                //}
                // 检查是否已在处理中
                // 如果订单ID已经在集合里，说明上一次轮询已经启动了打印任务，直接跳过，防止重复分单
               
                lock (_printingOrderIds)
                {
                    if (_printingOrderIds.Contains(order.OrderId))
                    {
                        isProcessing = true;
                    }
                }
                if (isProcessing) continue;
                Logger.Info($"订单{order.OrderId}附件开始下载...");
                // 订单状态不是已打印且下载状态是未下载
                if (order.OrderState != 3 && order.DownLoadStatus != "1")
                {
                    bool success = await _downloadService.DownloadOrderFilesAsync(order, _downloadPath, async (file) =>
                    {
                        //上报附件下载状态
                        if (!string.IsNullOrEmpty(file.Id.ToString()) && !file.FileName.Contains("封箱单."))
                        {
                            await _apiService.ReportDownloadStatus(order.OrderId, file.Id.ToString());
                        }
                    });

                    if (success)
                    {
                        // 在开始执行打印任务前，将ID加入集合 
                        _printingOrderIds.Add(order.OrderId);
                        Logger.Info($"订单{order.OrderId}已加入处理中集合。");
                        hasUpdates = true;
                    }
                }
                else
                {
                    //如果已下载，恢复内存中的文件路径列表！
                    _downloadService.PopulateLocalFilePaths(order, _downloadPath);
                }
            }
            //  处理分单打印
            //订单为未打印完成,且附件是已下载完成状态进入打印逻辑
            var readyOrders = orderList.Where(o => o.OrderState != 3 && o.DownLoadStatus == "1").ToList();

            foreach (var order in readyOrders)
            {
                if (isProcessing) continue;

                // 尝试分配打印机
                var device = await AllocatePrinterForOrder(order);
                Logger.Info($"订单{order.OrderId}开始分配设备...");
                if (device != null)
                {
                  
                    Logger.Info($"订单{order.OrderId}分配给设备{device.EquipmentName},准备打印...");

                    //上报订单分配给哪台设备
                    _ = _apiService.ReportOrderPrintEquipment(order.OrderId, device.Id.ToString());
                    // 分配成功，上报状态 1 (已接单/生产中)
                    _ = _apiService.ReportOrderStatus(order.OrderId, 1);

                    // 开始打印任务
                    _ = ExecutePrintingTask(order, device);

                    hasUpdates = true;
                }
            }


            if (hasUpdates)
            {
                dgvOrders.Refresh(); // 刷新表格显示状态
                RefreshDeviceListDisplay(); // 刷新设备状态
            }
        }

        private bool IsRuleMatchWithPriority(string rule, string reqSpec, string reqColor, string reqDouble, out int priority)
        {
            priority = int.MaxValue;

            var parts = rule.Split(':');
            if (parts.Length != 3)
                return false;

            string deviceSpec = parts[0];
            string deviceColor = parts[1];
            string deviceDouble = parts[2];

            // 规格
            if (deviceSpec != reqSpec)
                return false;

            // 单双面
            if (deviceDouble != reqDouble)
                return false;

            // 颜色 + 优先级
            if (reqColor == "彩色")
            {
                if (deviceColor != "彩色")
                    return false;

                priority = 0; // 彩色单 → 彩色机
                return true;
            }
            else // 黑白订单
            {
                if (deviceColor == "黑白")
                {
                    priority = 0; // 黑白机优先
                    return true;
                }

                if (deviceColor == "彩色")
                {
                    priority = 1; // 彩色机兜底
                    return true;
                }

                return false;
            }
        }


        /// <summary>
        /// 自动分单算法
        /// </summary>
        /// <param name="order"></param>
        private async Task<PrinterDevice> AllocatePrinterForOrder(PrintOrder order)
        {
            if (order.Files.Count == 0) return null;

            // 1. 提取订单需求 (简化逻辑：取第一个文件的打印规格，如 A4/A3)
            var firstFile = order.Files[0];
            string reqSpec = firstFile.TargetSpec;   // "A4"
            string reqColor = firstFile.TargetColor; // "黑白"
            string reqDouble = firstFile.TargetDouble;

            // 构造目标规则字符串
            string targetRule = $"{reqSpec}:{reqColor}:{reqDouble}";
            //输出当前设备状态
            if (deviceList != null && deviceList.Count > 0)
            {
                foreach (var item in deviceList)
                {
                    Logger.Info($"{item.EquipmentName}当前状态{item.Status},错误信息：{item.FaultInfo}");
                }
            }
            // 2. 查找匹配的打印机
            // 规则：
            // - 已管理 & 未禁用
            // - 状态可用 (正常/闲置/工作中)
            // - 规则匹配：设备的 DispatchRules (如 "A4:黑白") 必须包含订单的规格
            //   或者更严格匹配：ConfigPaper == reqSpec && ConfigColor == reqColor
            var suitableDevice = deviceList
                                .Where(d =>
                                    d.IsManaged &&
                                    !d.IsDisabled &&
                                    (d.Status == "正常" || d.Status == "闲置" || d.Status == "就绪" || d.Status == "警告") &&
                                    !string.IsNullOrWhiteSpace(d.DispatchRules))
                                .Select(d => new
                                {
                                    Device = d,
                                    Priority = d.DispatchRules
                                        .Split(';')
                                        .Select(r =>
                                        {
                                            int p;
                                            return IsRuleMatchWithPriority(
                                                r.Trim(),
                                                reqSpec,
                                                reqColor,
                                                reqDouble,
                                                out p)
                                                ? (int?)p
                                                : null;
                                        })
                                        .Where(p => p.HasValue)
                                        .Min() // 一个设备可能有多条规则，取最优
                                })
                                .Where(x => x.Priority.HasValue)
                                .OrderBy(x => x.Priority.Value)
                                .Select(x => x.Device)
                                .FirstOrDefault();



            // 3. 规格锁定逻辑检查 (30分钟规则)
            if (suitableDevice != null)
            {
                var check = await PrinterDispatchJudge.CheckAsync(suitableDevice);

                if (!check.CanDispatch)
                {
                    MessageBox.Show(check.Reason);
                    suitableDevice.Status = "故障";
                    suitableDevice.FaultInfo = check.Reason;
                    return suitableDevice;
                }
                //检测打印机是否真正可用

                //var result = await PrinterStatusDetector.CheckAsync(suitableDevice.SystemDriverName);
                //if (!result.IsAvailable)
                //{
                //    MessageBox.Show(result.Reason);
                //    suitableDevice.Status = "故障";
                //    suitableDevice.FaultInfo = result.Reason;
                //    return suitableDevice;
                //}

                // 检查锁定
                if (!string.IsNullOrEmpty(suitableDevice.CurrentLockedSpec))
                {
                    double idleMinutes = (DateTime.Now - suitableDevice.LastPrintTime).TotalMinutes;
                    if (idleMinutes > 30)
                    {
                        suitableDevice.CurrentLockedSpec = null; // 解锁
                    }
                    else if (suitableDevice.CurrentLockedSpec != reqSpec)
                    {
                        // 被锁定在其他规格，尝试寻找下一个匹配设备...
                        // (此处简化为由FirstOrDefault找第一个，实际可改为遍历所有匹配项)
                        return null;
                    }
                }

                // 锁定设备并分配
                suitableDevice.CurrentLockedSpec = reqSpec;

                order.PrinterName = suitableDevice.DisplayName;
                order.OrderState = 1; // 生产中
                suitableDevice.Status = "工作中";

                return suitableDevice;
            }
            else
            {
                order.PrinterName = "待分配 (无匹配设备)";
                return null;
            }
        }

        // 执行真实的打印任务
        // 流程：1.发送打印指令 -> 2.进度条模拟 -> 3.完成
        private async Task ExecutePrintingTask(PrintOrder order, PrinterDevice device)
        {
            try
            {
                int totalPages = order.TotalPages;

                int speedPpm = Math.Max(1, device.PrintSpeed);
                double pagesPerSecond = speedPpm / 60.0;
                int refreshInterval = 200;

                // [逻辑] 判断当前订单是否需要双面
                // 取第一个文件的要求作为整个订单的要求（通常一个订单内统一）
                bool isDuplex = order.Files.Count > 0 && order.Files[0].BeDouble == "2";

                EnsureOrderSourcePath(order);
                await _apiService.ReportOrderStatus(order.OrderId, 9);//上报订单状态打印中
                // 1. [真实打印] 遍历文件发送给系统打印机
                foreach (var file in order.Files)
                {
                    // 如果所有文件已经打印，直接把订单标记为已打印
                    if (order.Files != null && order.Files.All(f => f.PrintStatusStr == "已打印"))
                    {
                        Logger.Info($"文件id:{file.Id}，文件名：{file.FileName}文件打印状态已经是已打印了，无法发送任务到打印机");
                        file.ErrorMessage = "文件打印状态是已打印，无法发送任务到打印机";
                        order.OrderState = 3;
                        await _apiService.ReportOrderStatus(order.OrderId, 3);//上报订单状态打印完成
                        return;
                    }

                    // 如果有解压后的子文件，打印子文件；否则打印原文件
                    if (file.ExtractedFilePaths != null && file.ExtractedFilePaths.Count > 0)
                    {
                        foreach (var subPath in file.ExtractedFilePaths)
                        {
                            int printNum = 1;
                            if (file.TaskDetails != null)
                            {
                                foreach (var detail in file.TaskDetails)
                                {
                                    if (IsMatch(detail.Type, subPath))
                                    {
                                        printNum = detail.PrintNum;
                                        break;
                                    }
                                }
                                //源文件所在目录
                                string folder = Path.GetDirectoryName(subPath);
                                // 新增 Merged 目录
                                string mergedFolder = Path.Combine(folder, "Merged");
                                if (!Directory.Exists(mergedFolder))
                                {
                                    Directory.CreateDirectory(mergedFolder);
                                }

                                string fileNameWithoutExt = Path.GetFileNameWithoutExtension(subPath);
                                string mergedFileName = fileNameWithoutExt + "_merged.pdf";
                                string mergedPath = Path.Combine(mergedFolder, mergedFileName);
                                if (printNum > 1)
                                {
                                    var merged = await _apiService.mergePdf(subPath, printNum, mergedPath);
                                    if (merged)
                                    {
                                        await _printService.PrintFileAsync(mergedPath, device.SystemDriverName, isDuplex, 1);
                                    }
                                }
                                else
                                {
                                    await _printService.PrintFileAsync(subPath, device.SystemDriverName, isDuplex, 1);
                                }
                            }
                            else
                            {
                                await _printService.PrintFileAsync(subPath, device.SystemDriverName, isDuplex, 1);
                            }
                        }
                    }
                    else
                    {
                        string filePath = Path.Combine(order.SourceFilePath, file.FileName);
                        await _printService.PrintFileAsync(filePath, device.SystemDriverName, isDuplex, file.PrintNum);
                    }
                }

                Stopwatch sw = new Stopwatch();
                sw.Start();

                CheckAndResetDailyCounts();

                // 2. [模拟进度] 因为 Windows 打印是“发后即忘”，我们需要模拟物理打印时间
                while (order.ActualPagesValue < totalPages)
                {
                    if (device.IsDisabled || device.Status == "故障")
                    {
                        await Task.Delay(1000); continue;
                    }

                    await Task.Delay(refreshInterval);

                    int step = (int)Math.Ceiling(pagesPerSecond * (refreshInterval / 1000.0));
                    if (step < 1) step = 1;

                    int remainingStep = step;
                    foreach (var file in order.Files)
                    {
                        if (file.FileName.Contains("封箱单"))
                        {
                            file.PrintStatus = 2;
                            file.ActualPages = 1;
                            file.HistoryActualPages = 1;
                        }

                        if (remainingStep <= 0) break;

                        // 计算该文件的总任务页数 (修正算法)
                        int fileTotal = 0;
                        if (file.TaskDetails != null && file.TaskDetails.Count > 0)
                            fileTotal = file.TaskDetails.Sum(t => t.DocumentPages * t.PrintNum);
                        else
                            fileTotal = (file.PaperNum ?? 0) * (file.PrintNum ?? 0);

                        int filePrinted = file.ActualPages; // 当前文件已计算出的打印页数
                        int fileRemaining = fileTotal - filePrinted;

                        if (fileRemaining > 0)
                        {
                            file.PrintStatus = 1;//已下载"打印中";
                                                 // 这里分配的是"页数"，不是"份数"，因为进度条是按页走的
                            int allocatedPages = Math.Min(remainingStep, fileRemaining);
                            file.ActualPages += allocatedPages;
                            remainingStep -= allocatedPages;

                            // --- 计算截至当前份数的实际打印页数 ---
                            // 这里需要根据 TaskDetails 来精确计算页数
                            int actualPagesForFile = CalculateActualPrintedPages(file);
                            file.HistoryActualPages = actualPagesForFile;
                            //上报打印页数进度
                            if (!string.IsNullOrEmpty(file.Id.ToString()))
                            {
                                // 使用计算出的实际页数
                                _ = _apiService.ReportOrderPrintPages(order.OrderId, file.Id.ToString(), actualPagesForFile);
                            }
                            // if (file.ActualPages >= fileTotal) // 这个判断是错误的，fileTotal是页数，file.ActualPages是份数
                            if (file.ActualPages >= fileTotal) // 当已打印份数 >= 应打印份数时，该文件才算完成
                            {
                                file.PrintStatus = 2;// "已打印";
                                // 上报文件打印完成
                                if (!string.IsNullOrEmpty(file.Id.ToString()))
                                {
                                    _ = _apiService.ReportFilePrintStatus(order.OrderId, file.Id.ToString());
                                }
                            }
                        }

                    }
                    //order.ActualPagesValue = order.Files.Sum(f => f.ActualPages);
                    order.ActualPagesValue = order.Files.Sum(f => CalculateActualPrintedPages(f)); // 正确：累加实际页数

                    this.Invoke((MethodInvoker)delegate { dgvOrders.Refresh(); UpdateStatusBarCounts(); });
                }

                sw.Stop();
                device.DailyWorkSeconds += sw.Elapsed.TotalSeconds;

                // [核心修改] 累加页数到设备
                device.DailyPrintedPages += totalPages;
                // 3. 任务完成
                order.OrderState = 3;
                // 上报订单打印完成
                await _apiService.ReportOrderStatus(order.OrderId, 3);

                // [新增] 保存到本地 JSON 历史记录 (作为已完成凭证)
                // 此时 order 对象里已经包含了 ActualPagesValue 等最终数据
                // 使用 Task.Run 避免文件IO阻塞 UI

                _ = Task.Run(() => _historyService.SaveCompletedOrder(order));

                device.Status = "闲置";
                device.CurrentTaskInfo = "";
                CheckAndResetDailyCounts();
                device.DailyPrintedCount++;
                device.TotalPrintedOrders++;
                device.LastPrintTime = DateTime.Now;

                this.Invoke((MethodInvoker)delegate
                {
                    dgvOrders.Refresh();
                    RefreshDeviceListDisplay();
                    UpdateStatusBarCounts();
                    _storageService.Save(deviceList);
                });
            }
            catch (Exception ex)
            {
                Logger.Error($"打印异常：{ex.Message}");
            }
            finally
            {
                lock (_printingOrderIds) // 确保线程安全，虽然ExecutePrintingTask本身在Task.Run里，但以防万一
                {
                    _printingOrderIds.Remove(order.OrderId);
                    Logger.Info($"订单{order.OrderId}已从处理中集合移除。");
                }
            }
        }

        // 根据文件的 TaskDetails 和当前已打印份数，计算实际打印页数
        private int CalculateActualPrintedPages(OrderFileDetail file)
        {
            int totalActualPages = 0;
            int processedCopies = file.ActualPages; // 当前已处理的份数

            if (file.TaskDetails != null)
            {
                // 遍历 TaskDetails 来计算
                foreach (var detail in file.TaskDetails)
                {
                    int documentPages = detail.DocumentPages; // 文档原始页数
                    int printNum = detail.PrintNum; // 该类型文档的打印份数
                    int taskTotalPages = documentPages * printNum; // 该类型文档的任务总页数

                    if (processedCopies > 0)
                    {
                        // 计算当前已处理份数中有多少属于这个detail
                        int copiesForThisDetail = Math.Min(processedCopies, printNum);
                        totalActualPages += documentPages * copiesForThisDetail;
                        processedCopies -= copiesForThisDetail;

                        if (processedCopies <= 0) // 如果已处理完所有份数，则跳出
                        {
                            break;
                        }
                    }
                }
            }
            // 如果 TaskDetails 为空或未完全覆盖所有份数，则根据 PaperNum 和 PrintNum 计算剩余部分
            if (processedCopies > 0 && file.TaskDetails != null && file.TaskDetails.Any())
            {
                // 理论上，如果 TaskDetails 完整，processedCopies 在循环内就应该减到0或负数。
                // 如果到这里还有剩余，可能是 TaskDetails 不完整或逻辑错误。
                // 可以选择警告或使用默认逻辑。
                Logger.Warn($"CalculateActualPrintedPages: TaskDetails 未覆盖所有份数，剩余份数: {processedCopies}, 文件ID: {file.Id}");
                // 例如，假设剩余的都按第一个detail的页数计算（这是一种容错策略，具体取决于业务逻辑）
                // var defaultDetail = file.TaskDetails.First();
                // totalActualPages += (defaultDetail.DocumentPages ?? 0) * processedCopies;
            }
            // 如果 TaskDetails 为空，则退回到原来的逻辑（虽然这种情况可能不符合设计）
            else if (file.TaskDetails == null || !file.TaskDetails.Any())
            {

                Logger.Warn($"CalculateActualPrintedPages: TaskDetails 为 null 或 empty。无法精确计算实际打印页数。文件ID: {file.Id}");

                return 0;
            }

            return totalActualPages;
        }

        private bool IsMatch(int type, string path)
        {
            switch (type)
            {
                case 1: return path.Contains("校本作业练习手册");
                case 2: return path.Contains("答案解析");
                case 3: return path.Contains("教师讲义");
                case 4: return path.Contains("纯答题卡");
                case 5: return path.Contains("题目");
                default: return false;
            }
        }

        /// <summary>
        /// 更新底部状态栏统计
        /// </summary>
        private void UpdateStatusBarCounts()
        {
            int pendingOrders = orderList.Count(o => o.OrderState != 3);
            int printedOrders = orderList.Count(o => o.OrderState == 3);

            // 计算所有未完成订单的剩余页数总和
            int pendingPages = orderList
                .Where(o => o.OrderState != 3)
                .Sum(o => o.TotalPages - (o.ActualPagesValue > 0 ? o.ActualPagesValue : (o.ActualPages ?? 0)));

            lblPendingCount.Text = $"待打印: {pendingOrders} 单 ({pendingPages} 页)";
            lblPrintedCount.Text = $"已打印: {printedOrders} 单";
        }

    }
}
