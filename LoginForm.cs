using PrintApp.Services;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PrintApp
{
    /// <summary>
    /// 登录窗体
    /// 负责用户身份验证和云平台接口对接
    /// </summary>
    public partial class LoginForm : Form
    {
        private TextBox txtUser;
        private TextBox txtPass;
        private Button btnLogin;
        private CheckBox chkRemember; // 记住密码复选框
        private ApiService _apiService; // 注入服务
        private PictureBox pbEye;

        private const string CONFIG_FILE = "config.ini"; // 配置文件名
        private const string ENCRYPT_KEY = "PrintApp";   // 加密解密密钥(8位)

        /// <summary>
        /// 构造函数：初始化登录窗体
        /// </summary>
        public LoginForm()
        {
            this.Text = "系统登录";
            this.Size = new Size(400, 300);
            this.StartPosition = FormStartPosition.CenterScreen;
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.MaximizeBox = false; // 禁止最大化

            _apiService = new ApiService();
            InitializeUI();

            // 窗体加载时读取 config.ini 回填账号密码
            LoadSavedCredentialsFromFile();
        }

        /// <summary>
        /// 初始化界面控件 (标签, 文本框, 按钮)
        /// </summary>
        private void InitializeUI()
        {
            Label lblTitle = new Label { Text = "新印智能生产系统", Font = new Font("微软雅黑", 14, FontStyle.Bold), AutoSize = true, Location = new Point(110, 30) };

            Label lblUser = new Label { Text = "账号:", Location = new Point(50, 90), AutoSize = true };
            txtUser = new TextBox { Location = new Point(100, 87), Width = 200, Text = "" }; // Edu_C01  a123456方便测试预填 

            Label lblPass = new Label { Text = "密码:", Location = new Point(50, 140), AutoSize = true };
            txtPass = new TextBox { Location = new Point(100, 137), Width = 200, PasswordChar = '*', Text = "" };

            pbEye = new PictureBox
            {
                Size = new Size(20, 20),
                Location = new Point(txtPass.Right + 8, txtPass.Top + 2), // 稍微调整位置使其居中
                Cursor = Cursors.Hand,
                SizeMode = PictureBoxSizeMode.Zoom,
                // 初始状态为密码隐藏，显示“睁眼”图标（提示可查看）
                Image = DrawEyeIcon(isOpen: true, color: Color.Gray)
            };

            // 点击切换逻辑
            pbEye.Click += (s, e) =>
            {
                if (txtPass.PasswordChar == '*')
                {
                    // 切换为显示密码
                    txtPass.PasswordChar = '\0';
                    // 图标变为“闭眼/斜杠”（提示可隐藏），颜色变蓝表示激活
                    pbEye.Image = DrawEyeIcon(isOpen: false, color: Color.FromArgb(22, 155, 213));
                }
                else
                {
                    // 切换为隐藏密码
                    txtPass.PasswordChar = '*';
                    // 图标变为“睁眼”（提示可查看），颜色变回灰
                    pbEye.Image = DrawEyeIcon(isOpen: true, color: Color.Gray);
                }
            };

            // 记住密码复选框
            chkRemember = new CheckBox
            {
                Text = "记住账号和密码",
                Location = new Point(100, 175),
                AutoSize = true,
                Cursor = Cursors.Hand
            };

            btnLogin = new Button { Text = "登 录", Location = new Point(100, 210), Width = 200, Height = 40, BackColor = Color.DodgerBlue, ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
            btnLogin.Click += BtnLogin_Click;

            this.Controls.Add(lblTitle);
            this.Controls.Add(lblUser);
            this.Controls.Add(txtUser);
            this.Controls.Add(lblPass);
            this.Controls.Add(txtPass);
            this.Controls.Add(btnLogin);
            this.Controls.Add(pbEye);
            this.Controls.Add(chkRemember);
        }

        /// <summary>
        /// 从 config.ini 加载保存的凭据
        /// </summary>
        private void LoadSavedCredentialsFromFile()
        {
            try
            {
                string configPath = Path.Combine(Application.StartupPath, CONFIG_FILE);
                if (!File.Exists(configPath)) return;

                string[] lines = File.ReadAllLines(configPath);
                string savedUser = "";
                string savedPass = "";
                bool isRemember = false;

                foreach (var line in lines)
                {
                    string cleanLine = line.Trim();
                    if (cleanLine.StartsWith("SavedUser="))
                    {
                        // 读取并解密账号
                        string encUser = cleanLine.Substring("SavedUser=".Length);
                        savedUser = Decrypt(encUser);
                    }
                    else if (cleanLine.StartsWith("SavedPass="))
                    {
                        // 读取并解密密码
                        string encPass = cleanLine.Substring("SavedPass=".Length);
                        savedPass = Decrypt(encPass);
                    }
                    else if (cleanLine.StartsWith("IsRemember="))
                    {
                        bool.TryParse(cleanLine.Substring("IsRemember=".Length), out isRemember);
                    }
                }

                // 只有当 IsRemember 为 true 时才回填
                if (isRemember)
                {
                    txtUser.Text = savedUser;
                    txtPass.Text = savedPass;
                    chkRemember.Checked = true;
                }
            }
            catch (Exception ex)
            {
                // 加载出错不影响程序启动，只需忽略或记录日志
                System.Diagnostics.Debug.WriteLine($"加载凭据失败: {ex.Message}");
            }
        }

        /// <summary>
        /// 保存凭据到 config.ini (使用读-改-写模式，避免覆盖 Main.cs 保存的其他配置)
        /// </summary>
        private void SaveCredentialsToFile()
        {
            try
            {
                string configPath = Path.Combine(Application.StartupPath, CONFIG_FILE);
                List<string> lines = new List<string>();

                // 1. 如果文件存在，先读取所有行，保留 Main.cs 可能保存的 DownloadPath 等配置
                if (File.Exists(configPath))
                {
                    lines = File.ReadAllLines(configPath).ToList();
                }

                // 2. 准备要保存的数据
                bool isRemember = chkRemember.Checked;
                string encUser = isRemember ? Encrypt(txtUser.Text.Trim()) : "";
                string encPass = isRemember ? Encrypt(txtPass.Text.Trim()) : "";

                // 3. 更新或添加配置项
                UpdateOrAddConfigKey(lines, "SavedUser", encUser);
                UpdateOrAddConfigKey(lines, "SavedPass", encPass);
                UpdateOrAddConfigKey(lines, "IsRemember", isRemember.ToString());

                // 4. 写回文件
                File.WriteAllLines(configPath, lines);
            }
            catch (Exception ex)
            {
                MessageBox.Show("保存配置失败: " + ex.Message);
            }
        }

        /// <summary>
        /// 辅助方法：更新或添加配置行
        /// </summary>
        private void UpdateOrAddConfigKey(List<string> lines, string key, string value)
        {
            // 查找是否存在以 key= 开头的行
            int index = lines.FindIndex(l => l.Trim().StartsWith(key + "="));
            string newLine = $"{key}={value}";

            if (index != -1)
            {
                // 存在则替换
                lines[index] = newLine;
            }
            else
            {
                // 不存在则追加
                lines.Add(newLine);
            }
        }

        #region 加密解密辅助方法 (使用 DES 替代不可逆的 MD5)
        /// <summary>
        /// 加密字符串
        /// </summary>
        private string Encrypt(string pToEncrypt)
        {
            if (string.IsNullOrEmpty(pToEncrypt)) return "";
            try
            {
                using (DESCryptoServiceProvider des = new DESCryptoServiceProvider())
                {
                    byte[] inputByteArray = Encoding.UTF8.GetBytes(pToEncrypt);
                    des.Key = Encoding.ASCII.GetBytes(ENCRYPT_KEY);
                    des.IV = Encoding.ASCII.GetBytes(ENCRYPT_KEY);
                    using (MemoryStream ms = new MemoryStream())
                    {
                        using (CryptoStream cs = new CryptoStream(ms, des.CreateEncryptor(), CryptoStreamMode.Write))
                        {
                            cs.Write(inputByteArray, 0, inputByteArray.Length);
                            cs.FlushFinalBlock();
                            // 返回 Base64 字符串，看起来像 MD5 但可逆
                            StringBuilder ret = new StringBuilder();
                            foreach (byte b in ms.ToArray())
                            {
                                ret.AppendFormat("{0:X2}", b);
                            }
                            return ret.ToString();
                        }
                    }
                }
            }
            catch { return ""; }
        }

        /// <summary>
        /// 解密字符串
        /// </summary>
        private string Decrypt(string pToDecrypt)
        {
            if (string.IsNullOrEmpty(pToDecrypt)) return "";
            try
            {
                using (DESCryptoServiceProvider des = new DESCryptoServiceProvider())
                {
                    byte[] inputByteArray = new byte[pToDecrypt.Length / 2];
                    for (int x = 0; x < pToDecrypt.Length / 2; x++)
                    {
                        int i = (Convert.ToInt32(pToDecrypt.Substring(x * 2, 2), 16));
                        inputByteArray[x] = (byte)i;
                    }

                    des.Key = Encoding.ASCII.GetBytes(ENCRYPT_KEY);
                    des.IV = Encoding.ASCII.GetBytes(ENCRYPT_KEY);
                    using (MemoryStream ms = new MemoryStream())
                    {
                        using (CryptoStream cs = new CryptoStream(ms, des.CreateDecryptor(), CryptoStreamMode.Write))
                        {
                            cs.Write(inputByteArray, 0, inputByteArray.Length);
                            cs.FlushFinalBlock();
                            return Encoding.UTF8.GetString(ms.ToArray());
                        }
                    }
                }
            }
            catch { return ""; }
        }

        #endregion

        /// <summary>
        /// [新增] 动态绘制矢量眼睛图标
        /// </summary>
        /// <param name="isOpen">true=画睁眼(表示点击查看), false=画带斜杠的眼(表示点击隐藏)</param>
        /// <param name="color">线条颜色</param>
        private Bitmap DrawEyeIcon(bool isOpen, Color color)
        {
            Bitmap bmp = new Bitmap(20, 20);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias; // 抗锯齿，线条更平滑
                g.Clear(Color.Transparent);

                using (Pen p = new Pen(color, 1.5f))
                using (Brush b = new SolidBrush(color))
                {
                    // 1. 画眼睛轮廓 (上下两条贝塞尔曲线组成杏仁状)
                    Point p1 = new Point(2, 10);
                    Point p2 = new Point(10, 4);
                    Point p3 = new Point(18, 10);
                    Point p4 = new Point(10, 16);

                    g.DrawCurve(p, new Point[] { p1, p2, p3 }); // 上眼睑
                    g.DrawCurve(p, new Point[] { p1, p4, p3 }); // 下眼睑

                    // 2. 画眼珠
                    g.FillEllipse(b, new Rectangle(7, 7, 6, 6));

                    // 3. 如果是“不可见/闭眼”状态，画一条斜杠
                    if (!isOpen)
                    {
                        using (Pen slashPen = new Pen(color, 2f))
                        {
                            g.DrawLine(slashPen, 4, 16, 16, 4); // 左下到右上
                        }
                    }
                }
            }
            return bmp;
        }

        /// <summary>
        /// 登录按钮点击事件处理
        /// </summary>
        private async void BtnLogin_Click(object sender, EventArgs e)
        {
            string user = txtUser.Text.Trim();
            string pass = txtPass.Text.Trim();

            if (string.IsNullOrEmpty(user) || string.IsNullOrEmpty(pass))
            {
                MessageBox.Show("请输入账号密码");
                return;
            }

            // UI 交互优化：禁用按钮，显示加载中
            btnLogin.Enabled = false;
            btnLogin.Text = "登录中...";

            try
            {
                if (!await _apiService.CheckPaymentAsync())
                {
                    MessageBox.Show($"系统错误：未授权使用该软件，请联系软件提供商获取授权。", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }

                // 调用服务层 API
                var response = await _apiService.LoginAsync(user, pass);

                if (response.IsSuccess)
                {
                    // [新增] 登录成功后，保存凭据到 config.ini
                    SaveCredentialsToFile();
                    // 登录成功
                    this.DialogResult = DialogResult.OK;
                    this.Close();
                }
                else
                {
                    MessageBox.Show($"登录失败：{response.Message}", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"系统错误：{ex.Message}", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                btnLogin.Enabled = true;
                btnLogin.Text = "登 录";
            }
        }
    }
}
