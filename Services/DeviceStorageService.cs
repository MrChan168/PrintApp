using PrintApp.Model;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Xml.Serialization;

namespace PrintApp.Services
{
    /// <summary>
    /// 设备本地存储服务
    /// 作用：将打印机配置列表保存为 XML 文件，实现持久化
    /// </summary>
    public class DeviceStorageService
    {
        // 数据文件名为 devices_config.xml，保存在程序运行根目录
        private readonly string _filePath;

        public DeviceStorageService()
        {
            _filePath = Path.Combine(Application.StartupPath, "devices_config.xml");
        }

        /// <summary>
        /// 保存数据到本地磁盘
        /// </summary>
        public void Save(List<PrinterDevice> devices)
        {
            try
            {
                // 确保目录存在
                string dir = Path.GetDirectoryName(_filePath);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

                // 使用 XmlSerializer 进行序列化
                XmlSerializer serializer = new XmlSerializer(typeof(List<PrinterDevice>));
                using (StreamWriter writer = new StreamWriter(_filePath))
                {
                    serializer.Serialize(writer, devices);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"配置保存失败: {ex.Message}", "系统错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        /// <summary>
        /// 从本地磁盘加载数据
        /// </summary>
        public List<PrinterDevice> Load()
        {
            // 如果文件不存在，返回空列表
            if (!File.Exists(_filePath)) return new List<PrinterDevice>();

            try
            {
                XmlSerializer serializer = new XmlSerializer(typeof(List<PrinterDevice>));
                using (StreamReader reader = new StreamReader(_filePath))
                {
                    return (List<PrinterDevice>)serializer.Deserialize(reader);
                }
            }
            catch (Exception ex)
            {
                // 文件可能损坏，备份旧文件并返回空列表
                try
                {
                    File.Move(_filePath, _filePath + ".bak");
                    MessageBox.Show($"配置文件损坏，已重置。旧文件备份为: {_filePath}.bak");
                }
                catch { }

                return new List<PrinterDevice>();
            }
        }
    }
}
