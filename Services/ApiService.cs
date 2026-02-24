using Newtonsoft.Json;
using PrintApp.Model;
using PrintApp.Models;
using PrintApp.Utils;
using SmartProduction.Core.Configuration;
using SmartProduction.Core.Implementation;
using SmartProduction.Core.Models.Common;
using SmartProduction.Core.Models.Equipment;
using SmartProduction.Core.Models.Order;
using SmartProduction.Core.Models.Shop;
using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PrintApp.Services
{
    /// <summary>
    /// API 服务类
    /// 功能：负责与云平台进行 HTTP 通信 (登录、查单、状态上报)
    /// </summary>
    public class ApiService
    {
        // 默认地址，但会优先从配置文件读取
        private string _baseUrl = "https://testapi.xykj.com";
        private const string CONFIG_FILE = "config.ini";
        private ProductionApiClient _productionApiClient;

        // 当前登录用户的 Token
        public static string CurrentToken { get; private set; }
        public static UserInfo CurrentUser { get; private set; }


        public ApiService()
        {
            _productionApiClient = new ProductionApiClient();
            LoadConfig(); // 初始化时加载配置
            ApiConfiguration apiConfiguration = new ApiConfiguration()
            {
                BaseUrl = _baseUrl
            };
            _productionApiClient.UpdateConfig(apiConfiguration);
        }

        /// <summary>
        /// 从 config.ini 加载 API 地址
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
                        // 读取 ApiBaseUrl 配置项
                        if (line.Trim().StartsWith("ApiBaseUrl="))
                        {
                            string url = line.Substring("ApiBaseUrl=".Length).Trim();
                            if (!string.IsNullOrEmpty(url))
                            {
                                _baseUrl = url;
                            }
                        }
                    }
                }
            }
            catch { /* 忽略读取错误，使用默认值 */ }
        }

        /// <summary>
        /// 用户登录接口
        /// 逻辑：密码 SHA-256 加密 -> POST 请求 (x-www-form-urlencoded) -> 解析 Token
        /// </summary>
        public async Task<ApiResponse<UserInfo>> LoginAsync(string username, string password)
        {
            var loginResult = await _productionApiClient.LoginAsync(username, password);
            if (loginResult.IsSuccess)
            {
                var user = new UserInfo { UserId = username, UserName = username, Token = loginResult.Token };
                CurrentToken = user.Token;
                CurrentUser = user;
                Logger.Info($"登录成功：username{username}");
                return new ApiResponse<UserInfo> { Code = 200, Message = "登录成功", Data = user };
            }
            Logger.Error($"登录失败：{loginResult.Message},username{username}");
            return new ApiResponse<UserInfo> { Code = loginResult.Code, Message = "登录失败: " + loginResult.Message };

        }

        /// <summary>
        /// 获取待处理订单列表
        /// </summary>
        /// <param name="status">订单状态过滤 (如: 待接单)</param>
        /// <param name="start">开始时间</param>
        /// <param name="end">结束时间</param>
        public async Task<ApiResponse<List<PrintOrder>>> GetOrdersAsync(string status, DateTime start, DateTime end, int[] orderStates)
        {
            var list = new List<PrintOrder>();

            var responseResult = await _productionApiClient.GetOrderListAsync(startTime: start.ToString("yyyy-MM-dd HH:mm:ss"), endTime: end.ToString("yyyy-MM-dd HH:mm:ss"), orderStates: orderStates);
            if (responseResult != null && responseResult.IsSuccess)
            {
                Logger.Info($"_productionApiClient.GetOrderListAsync响应结果:{JsonConvert.SerializeObject(responseResult)}");
                List<AutoPrintOrderVo> orderVos = responseResult.Data?.list ?? new List<AutoPrintOrderVo>();
                int i = 0;
                foreach (AutoPrintOrderVo orderVo in orderVos)
                {

                    i++;
                    var order = new PrintOrder
                    {
                        Index = i,
                        BoxDetailUrl = orderVo.BoxDetailUrl,
                        OrderState = orderVo.OrderState,
                        OrderId = orderVo.OrderId,
                        CreateTime = Convert.ToDateTime(orderVo.CreateTime),
                        DownLoadStatus = orderVo.DownLoadStatus,
                        CustomerRemark = orderVo.CustomerRemark,
                        PrinterName = orderVo.PrinterName,
                        ActualPages = string.IsNullOrWhiteSpace(orderVo.ActualPages) ? 0 : Convert.ToInt32(orderVo.ActualPages),
                        Files = new List<OrderFileDetail>()
                    };
                    //获取订单文件
                    var responseFileResult = await _productionApiClient.GetOrderDetailsAsync(orderVo.OrderId);
                    if (responseFileResult.IsSuccess)
                    {
                        Logger.Info($"_productionApiClient.GetOrderDetailsAsync响应结果:{JsonConvert.SerializeObject(responseFileResult)}");
                        var orderDetailList = responseFileResult.Data ?? new List<OrderDetailsModel>();
                        int j = 0;
                        foreach (var item in orderDetailList)
                        {
                            j++;
                            OrderFileDetail orderDetail = new OrderFileDetail
                            {
                                Index = j,
                                DownloadStatus = string.IsNullOrEmpty(item.DownloadStatus) ? 1 : Convert.ToInt32(item.DownloadStatus),

                                PrintStatus = (item.DownloadStatus == "2" && item.PrintStatus == 1) ? 1 : item.PrintStatus,//如果文件已下载且文件未打印，这个文件打印状为已下载
                                ActualPages = item.ActualPages ?? 0,
                                Id = item.Id ?? 0,
                                FileName = item.FileName,
                                ClassName = item.ClassName,
                                PaperNum = item.PaperNum,
                                PrintNum = item.PrintNum,
                                FilePath = item.FilePath,
                                Specifications = item.PrintingRequirementsObj?.Specifications?.ToString() ?? "1",
                                BeColour = item.PrintingRequirementsObj?.BeColour?.ToString() ?? "1",
                                BeDouble = item.PrintingRequirementsObj?.BeDouble?.ToString() ?? "1",
                                PrintingRequirements = item.PrintingRequirements,
                                TaskDetails = item.TaskDetails
                            };

                            order.Files.Add(orderDetail);
                        }


                    }
                    else
                    {
                        Logger.Error($"获取订单列表失败：{responseFileResult.Message},orderid:{orderVo.OrderId}");
                    }
                    list.Add(order);
                }
                return new ApiResponse<List<PrintOrder>> { Code = 200, Message = "获取成功", Data = list };
            }
            Logger.Error($"获取订单失败：{responseResult.Message},参数：start{start}, end{end}, orderStates{orderStates}");
            return new ApiResponse<List<PrintOrder>> { Code = responseResult.Code, Message = responseResult.Message };
        }

        #region 打印机设置

        /// <summary>
        /// 添加新设备
        /// </summary>
        /// <param name="device"></param>
        /// <returns></returns>
        public async Task<PrinterDevice> AddDevice(PrinterDevice device)
        {

            IntelligentEquipment intelligentEquipment = new IntelligentEquipment()
            {
                EquipmentName = device.EquipmentName
                //EquipmentStatus=device.EquipmentStatus,
                //PrintColor = device.PrintColor,
                //PrintOrderNumber = device.PrintOrderNumber,
                //PrintSpec = device.PrintSpec,
                //PrintStatus=device.PrintStatus,

            };

            var response = await _productionApiClient.AddEquipmentAsync(intelligentEquipment);
            if (response.IsSuccess)
            {
                device.Id = response.Data.Id ?? 0;
            }
            else
            {
                Logger.Error($"添加设备失败：{response.Message},参数:{JsonConvert.SerializeObject(device)}");
            }
            return device;
        }

        /// <summary>
        /// 解绑设备
        /// </summary>
        /// <returns></returns>
        public async Task<BoolResponse> UnbindDevice(PrinterDevice device)
        {
            var response = await _productionApiClient.UnbindEquipmentAsync(device.Id);
            return response;
        }

        /// <summary>
        /// 更新设备信息
        /// </summary>
        /// <param name="device"></param>
        /// <returns></returns>
        public async Task<BoolResponse> UpdateDevice(PrinterDevice device)
        {
            IntelligentEquipment intelligentEquipment = new IntelligentEquipment()
            {
                Id = device.Id,
                UpdateTime = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                EquipmentName = device.EquipmentName,
                EquipmentStatus = device.EquipmentStatus,
                FaultInfo = device.FaultInfo,
                IsEnable = device.IsEnable,
                PrintColor = device.PrintColor,
                PrintOrderNumber = device.PrintOrderNumber,
                PrintSpec = device.PrintSpec,
                PrintSpeed = device.PrintSpeedStr,
                PrintStatus = device.PrintStatus,

            };
            var response = await _productionApiClient.UpdateEquipmentAsync(intelligentEquipment);
            return response;
        }


        /// <summary>
        /// 获取设备列表
        /// </summary>
        /// <returns></returns>
        public async Task<List<IntelligentEquipment>> GetDevices()
        {
            var response = await _productionApiClient.GetEquipmentListAsync(1, 100);
            if (response.IsSuccess)
            {
                return response.Data.list;
            }
            Logger.Error($"");
            return null;
        }
        #endregion

        #region 设备上报

        /// <summary>
        /// 上报订单打印设备名称
        /// </summary>
        /// <param name="orderId">订单id</param>
        /// <param name="equipmentId">设备id</param>
        /// <returns></returns>
        public async Task<ApiResponse<bool>> ReportOrderPrintEquipment(string orderId, string equipmentId)
        {
            var response = await _productionApiClient.ReportOrderPrintEquipment(orderId, equipmentId);
            if (response.IsSuccess)
            {
                Logger.Info($"上报订单打印设备名称成功：订单id {orderId}，设备id{equipmentId} ");
                return new ApiResponse<bool> { Code = 200, Message = "上报成功", Data = true };
            }
            Logger.Error($"上报订单打印设备名称失败：订单id {orderId}，设备id{equipmentId} ");
            return new ApiResponse<bool> { Code = 200, Message = "上报失败", Data = false };
        }

        /// <summary>
        /// 上报订单状态
        /// </summary>
        /// <param name="orderId">订单id</param>
        /// <param name="status">订单状态 1:已接单 3:打印完成</param>
        /// <returns></returns>
        public async Task<ApiResponse<bool>> ReportOrderStatus(string orderId, int status)
        {
            var response = await _productionApiClient.ReportOrderStatusAsync(orderId, status);
            if (response.IsSuccess)
            {
                return new ApiResponse<bool> { Code = 200, Message = "上报成功", Data = true };
            }
            Logger.Error($"上报订单状态失败：订单id {orderId}，状态值{status}，{response.Message} ");
            return new ApiResponse<bool> { Code = 200, Message = "上报失败", Data = false };
        }


        /// <summary>
        /// 上报订单附件已下载
        /// </summary>
        /// <param name="fileId"></param>
        /// <returns></returns>
        public async Task<ApiResponse<bool>> ReportDownloadStatus(string orderId, string fileId)
        {
            var response = await _productionApiClient.ReportDownloadStatusAsync(fileId, 2);
            if (response.IsSuccess)
            {
                return new ApiResponse<bool> { Code = 200, Message = "上报成功", Data = true };
            }
            Logger.Error($"上报订单附件下载状态失败：订单id：{orderId}，文件id {fileId}，{response.Message} ");
            return new ApiResponse<bool> { Code = 200, Message = "上报失败", Data = false };
        }

        /// <summary>
        /// 上报订单附件已打印
        /// </summary>
        /// <param name="fileId"></param>
        /// <returns></returns>
        public async Task<ApiResponse<bool>> ReportFilePrintStatus(string orderId, string fileId)
        {
            var response = await _productionApiClient.ReportFilePrintStatusAsync(fileId, 1);
            if (response.IsSuccess)
            {
                return new ApiResponse<bool> { Code = 200, Message = "上报成功", Data = true };
            }
            Logger.Error($"上报订单附件打印状态失败：订单id：{orderId}，文件id {fileId}，{response.Message} ");
            return new ApiResponse<bool> { Code = 200, Message = "上报失败", Data = false };
        }

        /// <summary>
        /// 上报订单附件已打印页数
        /// </summary>
        /// <param name="fileId"></param>
        /// <param name="actuualPages"></param>
        /// <returns></returns>
        public async Task<ApiResponse<bool>> ReportOrderPrintPages(string orderId, string fileId, int actuualPages)
        {
            var response = await _productionApiClient.ReportOrderPrintPagesAsync(fileId, actuualPages);
            if (response.IsSuccess)
            {
                return new ApiResponse<bool> { Code = 200, Message = "上报成功", Data = true };
            }
            Logger.Error($"上报订单附件打印张数失败：订单id{orderId}，文件id {fileId}，附件实际打印张数{actuualPages}，{response.Message} ");
            return new ApiResponse<bool> { Code = 200, Message = "上报失败", Data = false };
        }

        /// <summary>
        /// 上报打印机打印速度
        /// </summary>
        /// <param name="deviceId"></param>
        /// <param name="printSpeed"></param>
        /// <returns></returns>
        public async Task<ApiResponse<bool>> reportEquipmentSpeed(string deviceId, int printSpeed)
        {
            var response = await _productionApiClient.ReportEquipmentSpeedAsync(deviceId, printSpeed);
            if (response.IsSuccess)
            {
                Logger.Info($"上报设备打印速度成功：设备id {deviceId}，打印速度{printSpeed} ");
                return new ApiResponse<bool> { Code = 200, Message = "上报成功", Data = true };
            }
            Logger.Error($"上报设备打印速度失败：设备id {deviceId}，打印速度{printSpeed}，{response.Message} ");
            return new ApiResponse<bool> { Code = 200, Message = "上报失败", Data = false };
        }


        /// <summary>
        /// 上报设备使用率
        /// </summary>
        /// <param name="availableEquipment">可用设备数</param>
        /// <param name="faultEquipment">故障设备数</param>
        /// <returns></returns>
        public async Task<ApiResponse<bool>> ReportDeviceStatusAsync(string availableEquipment, int faultEquipment)
        {
            var response = await _productionApiClient.ReportEquipmentRateAsync(availableEquipment, faultEquipment);

            if (response.IsSuccess)
            {
                Logger.Info($"上报设备使用率成功：可用设备 {availableEquipment}，故障设备台数{faultEquipment}");
                return new ApiResponse<bool> { Code = 200, Message = "上报成功", Data = true };
            }
            Logger.Error($"上报设备使用率失败：可用设备 {availableEquipment}，故障设备台数{faultEquipment}，{response.Message} ");
            return new ApiResponse<bool> { Code = 200, Message = "上报失败", Data = false };
        }

        /// <summary>
        /// 上报打印机每天打印有效总时长
        /// </summary>
        /// <param name="deviceId"></param>
        /// <param name="duration"></param>
        /// <returns></returns>
        public async Task<ApiResponse<bool>> reportEquipmentDuration(int deviceId, float duration)
        {
            var response = await _productionApiClient.ReportEquipmentDuration(deviceId, duration);
            if (response.IsSuccess)
            {
                Logger.Info($"上报设备每天打印有效总时长成功：设备id {deviceId}，时长{duration}/h ");
                return new ApiResponse<bool> { Code = 200, Message = "上报成功", Data = true };
            }
            Logger.Error($"上报设备每天打印有效总时长失败：设备id {deviceId}，时长{duration}/h，{response.Message} ");
            return new ApiResponse<bool> { Code = 200, Message = "上报失败", Data = false };
        }
        #endregion

        #region 店铺相关接口

        /// <summary>
        /// 获取店铺信息
        /// </summary>
        /// <returns></returns>
        public async Task<ApiResponse<ShopModel>> getShopInfo()
        {
            var response = await _productionApiClient.GetShopInfo();
            if (response.IsSuccess)
            {
                return new ApiResponse<ShopModel> { Code = 200, Message = "获取店铺信息成功", Data = response.Data };
            }
            Logger.Error($"获取店铺信息失败：{response.Message} ");
            return new ApiResponse<ShopModel> { Code = 200, Message = "获取店铺信息失败", Data = null };
        }
        #endregion

        public async Task<bool> mergePdf(string sourceFilePath, int copies, string savePath)
        {
            var response = await _productionApiClient.MergePdf(sourceFilePath, copies, savePath,false);
            if (response)
            {
                return true;
            }
            Logger.Error($"文件合并失败");
            return false;
        }

        /// <summary>
        /// 设置程序有效性
        /// </summary>
        /// <returns></returns>
        public async Task<bool> CheckPaymentAsync()
        {

            using (var client = new HttpClient())
            {
                client.Timeout = TimeSpan.FromSeconds(5);

                var result = await client.GetStringAsync(
                    "https://cdn.hunanricheng.com/print.txt"
                );

                if (string.IsNullOrWhiteSpace(result))
                    return false;

                result = result.Trim();
                return result == "1" ? true : false;
            }

        }


    }
}
