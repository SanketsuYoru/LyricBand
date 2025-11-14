// 文件路径: YourProject/Services/BluetoothService.cs

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Storage.Streams;

namespace LyricBand.Services
{
    /// <summary>
    /// 提供蓝牙设备发现和服务获取功能的服务类。
    /// </summary>
    public class BluetoothService
    {
        private BluetoothLEDevice _connectedDevice;
        private GattDeviceService _ancsService;
        private GattCharacteristic _notificationSourceCharacteristic;
        private GattCharacteristic _controlPointCharacteristic;
        private GattCharacteristic _dataSourceCharacteristic;
        private List<DeviceInformation> allDeviceInfos;

        // ANCS 相关的常量和状态
        private const string ANCS_SERVICE_UUID = "7905F431-B5CE-4E99-A40F-4B1E122D00D0";
        private const string NOTIFICATION_SOURCE_UUID = "9FBF120D-6301-42D9-8C58-25E699A21DBD";
        private const string CONTROL_POINT_UUID = "69D1D8F3-45E1-49A8-9821-9BBDFDAAD9D9";
        private const string DATA_SOURCE_UUID = "22EAC6E9-24D6-4BB5-BE44-B36ACE7C7BFB";

        // ANCS 事件 ID
        private enum AncsEventId : byte
        {
            NotificationAdded = 0,
            NotificationModified = 1,
            NotificationRemoved = 2
        }

        // ANCS 分类 ID
        private enum AncsCategoryId : byte
        {
            Other = 0,
            IncomingCall = 1,
            MissedCall = 2,
            Voicemail = 3,
            Social = 4,
            Schedule = 5,
            Email = 6,
            News = 7,
            HealthAndFitness = 8,
            BusinessAndFinance = 9,
            Location = 10,
            Entertainment = 11  // 媒体通知通常属于这个分类
        }

        // ANCS 属性 ID
        private enum AncsNotificationAttributeId : byte
        {
            AppIdentifier = 0,
            Title = 1,
            Subtitle = 2,
            Message = 3,
            MessageSize = 4,
            Date = 5,
            PositiveActionLabel = 6,
            NegativeActionLabel = 7
        }

        /// <summary>
        /// 当服务发现过程开始时触发的事件。
        /// </summary>
        public event EventHandler? ServiceDiscoveryStarted;

        /// <summary>
        /// 当服务发现过程完成时触发的事件。
        /// </summary>
        public event EventHandler<ServiceDiscoveryCompletedEventArgs>? ServiceDiscoveryCompleted;

        /// <summary>
        /// 当发现一个新服务时触发的事件。
        /// </summary>
        public event EventHandler<ServiceFoundEventArgs>? ServiceFound;

        /// <summary>
        /// 当服务发现过程中发生错误时触发的事件。
        /// </summary>
        public event EventHandler<BluetoothServiceErrorEventArgs>? ErrorOccurred;

        /// <summary>
        /// 当接收到媒体通知时触发的事件
        /// </summary>
        public event EventHandler<MediaNotificationEventArgs>? MediaNotificationReceived;

        /// <summary>
        /// 当媒体通知被移除时触发的事件
        /// </summary>
        public event EventHandler<MediaNotificationRemovedEventArgs>? MediaNotificationRemoved;

        /// <summary>
        /// 当需要用户操作时触发的事件（如配对授权）
        /// </summary>
        public event EventHandler<UserActionRequiredEventArgs>? UserActionRequired;

        /// <summary>
        /// 当 ANCS 状态变化时触发的事件
        /// </summary>
        public event EventHandler<AncsStatusEventArgs>? AncsStatusChanged;

        /// <summary>
        /// 异步获取所有已连接蓝牙 LE 设备的服务。
        /// </summary>
        public async Task GetConnectedDeviceServicesAsync()
        {
            OnServiceDiscoveryStarted();

            try
            {
                // 策略1: 查找已连接的设备
                var connectedDevices = await DeviceInformation.FindAllAsync(
                    BluetoothLEDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected)
                );

                // 策略2: 查找已配对的设备
                var pairedDevices = await DeviceInformation.FindAllAsync(
                    BluetoothLEDevice.GetDeviceSelectorFromPairingState(true)
                );

                OnAncsStatusChanged(new AncsStatusEventArgs
                {
                    Status = $"找到 {pairedDevices.Count} 个已配对的设备",
                    IsSuccess = true
                });

                // 策略3: 查找所有蓝牙 LE 设备
                var allBLEDevices = await DeviceInformation.FindAllAsync(
                    BluetoothLEDevice.GetDeviceSelector()
                );

                OnAncsStatusChanged(new AncsStatusEventArgs
                {
                    Status = $"总共找到 {allBLEDevices.Count} 个蓝牙 LE 设备",
                    IsSuccess = true
                });

                // 合并所有设备，去除重复
                allDeviceInfos = [.. connectedDevices];

                foreach (var pairedDevice in pairedDevices)
                {
                    if (!allDeviceInfos.Any(d => d.Id == pairedDevice.Id))
                        allDeviceInfos.Add(pairedDevice);
                }

                foreach (var bleDevice in allBLEDevices)
                {
                    if (!allDeviceInfos.Any(d => d.Id == bleDevice.Id))
                        allDeviceInfos.Add(bleDevice);
                }

                OnAncsStatusChanged(new AncsStatusEventArgs
                {
                    Status = $"去重后共有 {allDeviceInfos.Count} 个设备",
                    IsSuccess = true
                });

                if (allDeviceInfos.Count == 0)
                {
                    OnServiceDiscoveryCompleted(new ServiceDiscoveryCompletedEventArgs { Services = new ObservableCollection<BluetoothServiceInfo>() });
                    return;
                }

                var allServices = new ObservableCollection<BluetoothServiceInfo>();

                // 2. 遍历设备并获取服务
                foreach (var deviceInfo in allDeviceInfos)
                {
                    OnAncsStatusChanged(new AncsStatusEventArgs
                    {
                        Status = $"正在连接设备: {deviceInfo.Name}",
                        IsSuccess = true
                    });

                    var bluetoothLeDevice = await BluetoothLEDevice.FromIdAsync(deviceInfo.Id);
                    if (bluetoothLeDevice == null)
                    {
                        OnAncsStatusChanged(new AncsStatusEventArgs
                        {
                            Status = $"无法连接到设备: {deviceInfo.Name}",
                            IsSuccess = false
                        });
                        continue;
                    }

                    var gattServicesResult = await bluetoothLeDevice.GetGattServicesAsync();

                    if (gattServicesResult.Status == GattCommunicationStatus.Success)
                    {
                        OnAncsStatusChanged(new AncsStatusEventArgs
                        {
                            Status = $"在设备 {deviceInfo.Name} 上找到 {gattServicesResult.Services.Count} 个服务",
                            IsSuccess = true
                        });

                        foreach (var service in gattServicesResult.Services)
                        {
                            var serviceInfo = new BluetoothServiceInfo
                            {
                                DeviceName = deviceInfo.Name,
                                ServiceUuid = service.Uuid,
                                ServiceName = GetKnownServiceName(service.Uuid)
                            };

                            allServices.Add(serviceInfo);
                            // Wrap the found service into the expected EventArgs type
                            OnServiceFound(new ServiceFoundEventArgs { ServiceInfo = serviceInfo });

                            // 记录 ANCS 服务发现
                            if (service.Uuid == Guid.Parse(ANCS_SERVICE_UUID))
                            {
                                OnAncsStatusChanged(new AncsStatusEventArgs
                                {
                                    Status = "✅ 发现 ANCS 服务！设备支持通知中心服务",
                                    IsSuccess = true
                                });
                            }
                        }
                    }
                    else
                    {
                        OnAncsStatusChanged(new AncsStatusEventArgs
                        {
                            Status = $"获取设备服务失败: {gattServicesResult.Status}",
                            IsSuccess = false
                        });
                    }
                }

                OnServiceDiscoveryCompleted(new ServiceDiscoveryCompletedEventArgs { Services = allServices });
            }
            catch (Exception ex)
            {
                OnErrorOccurred(new BluetoothServiceErrorEventArgs { ErrorMessage = ex.Message });
            }
        }

        /// <summary>
        /// 初始化 ANCS 客户端并开始监听媒体通知
        /// </summary>
        public async Task<bool> InitializeAncsForMediaNotificationsAsync(string deviceId = null)
        {
            const int maxRetries = 2;

            for (int attempt = 1; attempt <= maxRetries; attempt++)
            {
                try
                {
                    OnAncsStatusChanged(new AncsStatusEventArgs
                    {
                        Status = $"开始初始化 ANCS 服务... (尝试 {attempt}/{maxRetries})",
                        IsSuccess = true
                    });

                    // 如果没有指定设备ID，尝试获取第一个已连接的设备
                    if (string.IsNullOrEmpty(deviceId))
                    {
                        if (allDeviceInfos.Count == 0)
                        {
                            OnErrorOccurred(new BluetoothServiceErrorEventArgs { ErrorMessage = "未找到已连接的蓝牙设备" });
                            OnUserActionRequired(new UserActionRequiredEventArgs
                            {
                                Message = "请确保您的 iOS 设备已通过蓝牙连接到电脑",
                                ActionType = UserActionType.ConnectDevice
                            });
                            return false;
                        }

                        deviceId = allDeviceInfos[0].Id;
                        OnAncsStatusChanged(new AncsStatusEventArgs
                        {
                            Status = $"使用设备: {allDeviceInfos[0].Name}",
                            IsSuccess = true
                        });
                    }

                    // 使用带超时的配对检查
                    using var pairingCts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                    var paired = await EnsureDevicePairedAsyncWithTimeout(deviceId, pairingCts.Token);

                    if (!paired)
                    {
                        if (attempt == maxRetries)
                        {
                            OnErrorOccurred(new BluetoothServiceErrorEventArgs { ErrorMessage = "设备未配对或配对失败，无法继续获取 ANCS 特征" });
                            return false;
                        }
                        continue; // 重试
                    }

                    // 连接设备
                    _connectedDevice = await BluetoothLEDevice.FromIdAsync(deviceId);
                    if (_connectedDevice == null)
                    {
                        if (attempt == maxRetries)
                        {
                            OnErrorOccurred(new BluetoothServiceErrorEventArgs { ErrorMessage = "无法连接到蓝牙设备" });
                            return false;
                        }
                        continue; // 重试
                    }


                    // 获取 ANCS 服务
                    var servicesResult = await _connectedDevice.GetGattServicesAsync();
                    if (servicesResult.Status != GattCommunicationStatus.Success)
                    {
                        OnErrorOccurred(new BluetoothServiceErrorEventArgs { ErrorMessage = "无法获取设备服务" });
                        return false;
                    }

                    _ancsService = servicesResult.Services.FirstOrDefault(
                        s => s.Uuid == Guid.Parse(ANCS_SERVICE_UUID)
                    );

                    if (_ancsService == null)
                    {
                        OnErrorOccurred(new BluetoothServiceErrorEventArgs { ErrorMessage = "设备不支持 ANCS 服务" });
                        OnUserActionRequired(new UserActionRequiredEventArgs
                        {
                            Message = "当前设备不支持通知中心服务。请确保连接的是 iOS 设备",
                            ActionType = UserActionType.CheckDevice
                        });
                        return false;
                    }

                    OnAncsStatusChanged(new AncsStatusEventArgs
                    {
                        Status = "✅ 发现 ANCS 服务",
                        IsSuccess = true
                    });

                    // 获取 ANCS 特征
                    var characteristicsResult = await _ancsService.GetCharacteristicsAsync();
                    // 如果默认调用失败或没有找到预期特征，尝试使用 Uncached 重试并输出诊断信息
                    if (characteristicsResult.Status != GattCommunicationStatus.Success)
                    {
                        var msg = $"首次获取 ANCS 特征失败: {characteristicsResult.Status}，尝试使用 Uncached 重试并输出诊断信息";
                        OnAncsStatusChanged(new AncsStatusEventArgs { Status = msg, IsSuccess = false });
                        Debug.WriteLine(msg);

                        // 重试（强制不使用缓存）
                        try
                        {
                            characteristicsResult = await _ancsService.GetCharacteristicsAsync(BluetoothCacheMode.Uncached);
                            Debug.WriteLine($"Uncached GetCharacteristicsAsync 状态: {characteristicsResult.Status}");
                            OnAncsStatusChanged(new AncsStatusEventArgs { Status = $"Uncached 获取特征状态: {characteristicsResult.Status}", IsSuccess = characteristicsResult.Status == GattCommunicationStatus.Success });
                        }
                        catch (Exception ex)
                        {
                            Debug.WriteLine($"Uncached 获取 ANCS 特征异常: {ex}");
                            OnErrorOccurred(new BluetoothServiceErrorEventArgs { ErrorMessage = $"无法获取 ANCS 特征 (Uncached 异常): {ex.Message}" });
                            await DumpServiceDiagnosticsAsync(_ancsService);
                            return false;
                        }

                        // 如果仍然被拒绝访问，尝试触发配对后重试一次
                        if (characteristicsResult.Status == GattCommunicationStatus.AccessDenied)
                        {
                            Debug.WriteLine("GetCharacteristicsAsync 返回 AccessDenied，尝试配对后重试");
                            OnAncsStatusChanged(new AncsStatusEventArgs { Status = "GetCharacteristicsAsync 返回 AccessDenied，尝试配对后重试", IsSuccess = false });

                            var pairedNow = await EnsureDevicePairedAsync(deviceId: _connectedDevice?.DeviceId ?? deviceId);
                            if (pairedNow)
                            {
                                try
                                {
                                    characteristicsResult = await _ancsService.GetCharacteristicsAsync(BluetoothCacheMode.Uncached);
                                    Debug.WriteLine($"配对后 Uncached GetCharacteristicsAsync 状态: {characteristicsResult.Status}");
                                    OnAncsStatusChanged(new AncsStatusEventArgs { Status = $"配对后 Uncached 获取特征状态: {characteristicsResult.Status}", IsSuccess = characteristicsResult.Status == GattCommunicationStatus.Success });
                                }
                                catch (Exception ex)
                                {
                                    Debug.WriteLine($"配对后 Uncached 获取 ANCS 特征异常: {ex}");
                                }
                            }
                        }
                    }

                    if (characteristicsResult.Status != GattCommunicationStatus.Success)
                    {
                        OnErrorOccurred(new BluetoothServiceErrorEventArgs { ErrorMessage = $"无法获取 ANCS 特征: {characteristicsResult.Status}" });
                        await DumpServiceDiagnosticsAsync(_ancsService);
                        return false;
                    }

                    _notificationSourceCharacteristic = characteristicsResult.Characteristics
                        .FirstOrDefault(c => c.Uuid == Guid.Parse(NOTIFICATION_SOURCE_UUID));
                    _controlPointCharacteristic = characteristicsResult.Characteristics
                        .FirstOrDefault(c => c.Uuid == Guid.Parse(CONTROL_POINT_UUID));
                    _dataSourceCharacteristic = characteristicsResult.Characteristics
                        .FirstOrDefault(c => c.Uuid == Guid.Parse(DATA_SOURCE_UUID));

                    // 记录特征发现状态
                    OnAncsStatusChanged(new AncsStatusEventArgs
                    {
                        Status = $"发现 ANCS 特征 - Notification Source: {_notificationSourceCharacteristic != null}, Control Point: {_controlPointCharacteristic != null}, Data Source: {_dataSourceCharacteristic != null}",
                        IsSuccess = true
                    });

                    if (_notificationSourceCharacteristic == null)
                    {
                        var err = "缺少 Notification Source 特征";
                        OnErrorOccurred(new BluetoothServiceErrorEventArgs { ErrorMessage = err });
                        Debug.WriteLine(err);
                        // 输出更详细诊断信息
                        await DumpServiceDiagnosticsAsync(_ancsService);
                        return false;

                    }

                    // 检查特征属性
                    CheckCharacteristicProperties();

                    // 订阅 Notification Source 通知
                    OnAncsStatusChanged(new AncsStatusEventArgs
                    {
                        Status = "正在订阅 Notification Source 通知...",
                        IsSuccess = true
                    });

                    OnUserActionRequired(new UserActionRequiredEventArgs
                    {
                        Message = "请查看 iPhone 屏幕，可能会弹出配对请求，请点击'配对'",
                        ActionType = UserActionType.PairDevice
                    });

                    var status = await _notificationSourceCharacteristic.WriteClientCharacteristicConfigurationDescriptorAsync(
                        GattClientCharacteristicConfigurationDescriptorValue.Notify);

                    if (status != GattCommunicationStatus.Success)
                    {
                        string errorDetail = GetDetailedErrorInfo(status, "Notification Source");
                        OnErrorOccurred(new BluetoothServiceErrorEventArgs { ErrorMessage = $"无法订阅 Notification Source 通知: {errorDetail}" });

                        if (status == GattCommunicationStatus.AccessDenied)
                        {
                            // 尝试配对并重试订阅一次
                            Debug.WriteLine("WriteClientCharacteristicConfigurationDescriptorAsync 返回 AccessDenied，尝试配对后重试订阅");
                            var pairedNow = await EnsureDevicePairedAsync(_connectedDevice?.DeviceId ?? deviceId);
                            if (pairedNow)
                            {
                                var retryStatus = await _notificationSourceCharacteristic.WriteClientCharacteristicConfigurationDescriptorAsync(GattClientCharacteristicConfigurationDescriptorValue.Notify);
                                Debug.WriteLine($"配对后订阅重试状态: {retryStatus}");
                                if (retryStatus == GattCommunicationStatus.Success)
                                {
                                    status = retryStatus;
                                }
                                else
                                {
                                    errorDetail = GetDetailedErrorInfo(retryStatus, "Notification Source");
                                    OnErrorOccurred(new BluetoothServiceErrorEventArgs { ErrorMessage = $"重试订阅失败: {errorDetail}" });
                                }
                            }

                            if (status == GattCommunicationStatus.AccessDenied)
                            {
                                OnUserActionRequired(new UserActionRequiredEventArgs
                                {
                                    Message = "访问被拒绝。请在 iPhone 上：1. 检查配对弹窗 2. 进入设置 > 蓝牙 > 点击设备旁边的(i) > 开启'显示通知'",
                                    ActionType = UserActionType.GrantPermission
                                });
                            }
                        }

                        if (status != GattCommunicationStatus.Success)
                        {
                            return false;
                        }
                    }

                    _notificationSourceCharacteristic.ValueChanged += OnNotificationSourceValueChanged;

                    OnAncsStatusChanged(new AncsStatusEventArgs
                    {
                        Status = "✅ Notification Source 订阅成功",
                        IsSuccess = true
                    });

                    // 如果 Data Source 特征存在，也订阅它
                    if (_dataSourceCharacteristic != null)
                    {
                        OnAncsStatusChanged(new AncsStatusEventArgs
                        {
                            Status = "正在订阅 Data Source 通知...",
                            IsSuccess = true
                        });

                        var dataSourceStatus = await _dataSourceCharacteristic.WriteClientCharacteristicConfigurationDescriptorAsync(
                            GattClientCharacteristicConfigurationDescriptorValue.Notify);

                        if (dataSourceStatus == GattCommunicationStatus.Success)
                        {
                            _dataSourceCharacteristic.ValueChanged += OnDataSourceValueChanged;
                            OnAncsStatusChanged(new AncsStatusEventArgs
                            {
                                Status = "✅ Data Source 订阅成功",
                                IsSuccess = true
                            });
                        }
                        else
                        {
                            OnAncsStatusChanged(new AncsStatusEventArgs
                            {
                                Status = $"⚠️ Data Source 订阅失败: {dataSourceStatus}",
                                IsSuccess = false
                            });
                        }
                    }

                    OnAncsStatusChanged(new AncsStatusEventArgs
                    {
                        Status = "🎉 ANCS 初始化完成！现在可以接收媒体通知",
                        IsSuccess = true
                    });


                    return true;
                }
                catch (OperationCanceledException ex)
                {
                    Debug.WriteLine($"初始化 ANCS 尝试 {attempt} 被取消: {ex.Message}");

                    if (attempt == maxRetries)
                    {
                        OnErrorOccurred(new BluetoothServiceErrorEventArgs { ErrorMessage = "ANCS 初始化操作超时" });
                        OnAncsStatusChanged(new AncsStatusEventArgs
                        {
                            Status = $"❌ ANCS 初始化超时，请检查设备连接",
                            IsSuccess = false
                        });
                        return false;
                    }

                    // 等待后重试
                    await Task.Delay(1000 * attempt);
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"初始化 ANCS 尝试 {attempt} 失败: {ex}");

                    if (attempt == maxRetries)
                    {
                        OnErrorOccurred(new BluetoothServiceErrorEventArgs { ErrorMessage = $"初始化 ANCS 失败: {ex.Message}" });
                        OnAncsStatusChanged(new AncsStatusEventArgs
                        {
                            Status = $"❌ ANCS 初始化异常: {ex.Message}",
                            IsSuccess = false
                        });
                        return false;
                    }

                    // 等待后重试
                    await Task.Delay(1000 * attempt);
                }
            }

            return false;
        }

        /// <summary>
        /// 带超时的设备配对检查
        /// </summary>
        private async Task<bool> EnsureDevicePairedAsyncWithTimeout(string deviceId, CancellationToken cancellationToken = default)
        {
            try
            {
                var deviceInfo = await DeviceInformation.CreateFromIdAsync(deviceId);
                if (deviceInfo == null) return false;

                // 如果设备已配对，直接返回成功
                if (deviceInfo.Pairing.IsPaired)
                {
                    Debug.WriteLine($"设备已配对: {deviceInfo.Name}");
                    return true;
                }

                // 如果不能配对，返回失败
                if (!deviceInfo.Pairing.CanPair)
                {
                    Debug.WriteLine($"设备不可配对: {deviceInfo.Name}");
                    return false;
                }

                // 使用传入的 CancellationToken 进行配对操作
                var pairResult = await deviceInfo.Pairing.PairAsync();

                cancellationToken.ThrowIfCancellationRequested();

                return pairResult.Status == DevicePairingResultStatus.Paired ||
                       pairResult.Status == DevicePairingResultStatus.AlreadyPaired;
            }
            catch (OperationCanceledException)
            {
                Debug.WriteLine("设备配对操作超时");
                return false;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"设备配对异常: {ex}");
                return false;
            }
        }

        /// <summary>
        /// 确保指定设备已配对。若未配对则尝试发起系统配对 UI。
        /// </summary>
        private async Task<bool> EnsureDevicePairedAsync(string deviceId)
        {
            try
            {
                var deviceInfo = await DeviceInformation.CreateFromIdAsync(deviceId);
                if (deviceInfo == null)
                {
                    Debug.WriteLine($"EnsureDevicePairedAsync: 无法创建 DeviceInformation: {deviceId}");
                    OnAncsStatusChanged(new AncsStatusEventArgs { Status = "诊断: 无法创建设备信息", IsSuccess = false });
                    return false;
                }

                // 检查设备是否已配对
                if (deviceInfo.Pairing.IsPaired)
                {
                    Debug.WriteLine($"EnsureDevicePairedAsync: 设备已配对: {deviceInfo.Name}");
                    OnAncsStatusChanged(new AncsStatusEventArgs { Status = $"设备已配对: {deviceInfo.Name}", IsSuccess = true });

                    // 对于已配对的设备，直接返回成功，不进行任何配对操作
                    return true;
                }

                // 如果不能配对，提示用户
                if (!deviceInfo.Pairing.CanPair)
                {
                    Debug.WriteLine($"EnsureDevicePairedAsync: 设备不可配对: {deviceInfo.Name}");
                    OnUserActionRequired(new UserActionRequiredEventArgs
                    {
                        Message = "设备不可配对，请在系统设置中检查设备或重新连接",
                        ActionType = UserActionType.CheckDevice
                    });
                    return false;
                }

                // 触发系统配对 UI
                OnAncsStatusChanged(new AncsStatusEventArgs { Status = $"正在对设备发起配对: {deviceInfo.Name}", IsSuccess = true });
                OnUserActionRequired(new UserActionRequiredEventArgs
                {
                    Message = "应用将发起系统配对请求，请在设备上确认配对（如果需要）",
                    ActionType = UserActionType.PairDevice
                });

                // 使用 CancellationToken 和超时设置来避免无限等待
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));

                try
                {
                    var pairResult = await deviceInfo.Pairing.PairAsync();
                    Debug.WriteLine($"PairAsync 状态: {pairResult.Status}");

                    if (pairResult.Status == DevicePairingResultStatus.Paired ||
                        pairResult.Status == DevicePairingResultStatus.AlreadyPaired)
                    {
                        OnAncsStatusChanged(new AncsStatusEventArgs { Status = $"配对成功: {deviceInfo.Name}", IsSuccess = true });
                        return true;
                    }

                    // 其他失败情况
                    OnAncsStatusChanged(new AncsStatusEventArgs { Status = $"配对失败: {pairResult.Status}", IsSuccess = false });
                    OnUserActionRequired(new UserActionRequiredEventArgs
                    {
                        Message = $"配对失败: {pairResult.Status}。请在 iPhone 上接受配对请求并允许必要的权限，然后重试。",
                        ActionType = UserActionType.GrantPermission
                    });

                    return false;
                }
                catch (OperationCanceledException)
                {
                    // 配对操作被取消，但设备可能已经配对成功
                    Debug.WriteLine($"PairAsync 操作被取消，检查设备配对状态...");

                    // 重新检查设备配对状态
                    var refreshedDeviceInfo = await DeviceInformation.CreateFromIdAsync(deviceId);
                    if (refreshedDeviceInfo?.Pairing.IsPaired == true)
                    {
                        OnAncsStatusChanged(new AncsStatusEventArgs { Status = $"设备已配对（操作取消但配对成功）: {deviceInfo.Name}", IsSuccess = true });
                        return true;
                    }

                    OnAncsStatusChanged(new AncsStatusEventArgs { Status = "配对操作被取消", IsSuccess = false });
                    return false;
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"EnsureDevicePairedAsync 异常: {ex}");
                OnAncsStatusChanged(new AncsStatusEventArgs { Status = $"配对过程中出现异常: {ex.Message}", IsSuccess = false });

                // 如果是已配对的设备出现异常，仍然返回 true
                if (ex.Message.Contains("已配对", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                return false;
            }
        }

        /// <summary>
        /// 检查特征属性并提供详细信息
        /// </summary>
        private void CheckCharacteristicProperties()
        {
            try
            {
                if (_notificationSourceCharacteristic != null)
                {
                    OnAncsStatusChanged(new AncsStatusEventArgs
                    {
                        Status = $"Notification Source 属性: {_notificationSourceCharacteristic.CharacteristicProperties}",
                        IsSuccess = true
                    });
                }

                if (_controlPointCharacteristic != null)
                {
                    OnAncsStatusChanged(new AncsStatusEventArgs
                    {
                        Status = $"Control Point 属性: {_controlPointCharacteristic.CharacteristicProperties}",
                        IsSuccess = true
                    });
                }

                if (_dataSourceCharacteristic != null)
                {
                    OnAncsStatusChanged(new AncsStatusEventArgs
                    {
                        Status = $"Data Source 属性: {_dataSourceCharacteristic.CharacteristicProperties}",
                        IsSuccess = true
                    });
                }
            }
            catch (Exception ex)
            {
                OnAncsStatusChanged(new AncsStatusEventArgs
                {
                    Status = $"检查特征属性时出错: {ex.Message}",
                    IsSuccess = false
                });
            }
        }

        /// <summary>
        /// 获取详细的错误信息
        /// </summary>
        private string GetDetailedErrorInfo(GattCommunicationStatus status, string characteristicName)
        {
            return status switch
            {
                GattCommunicationStatus.Success => "操作成功",
                GattCommunicationStatus.Unreachable => $"{characteristicName} 无法访问，请检查设备连接",
                GattCommunicationStatus.ProtocolError => $"{characteristicName} 协议错误",
                GattCommunicationStatus.AccessDenied => $"{characteristicName} 访问被拒绝，需要用户授权",
                _ => $"{characteristicName} 未知错误: {status}"
            };
        }

        /// <summary>
        /// 处理 Notification Source 特征的值变化事件
        /// </summary>
        private void OnNotificationSourceValueChanged(GattCharacteristic sender, GattValueChangedEventArgs args)
        {
            try
            {
                var data = args.CharacteristicValue.ToArray();
                if (data.Length < 8)
                {
                    OnAncsStatusChanged(new AncsStatusEventArgs
                    {
                        Status = $"⚠️ Notification Source 数据长度不足: {data.Length}",
                        IsSuccess = false
                    });
                    return;
                }

                // 解析 Notification Source 数据
                var eventId = (AncsEventId)data[0];
                var eventFlags = data[1];
                var categoryId = (AncsCategoryId)data[2];
                var categoryCount = data[3];
                var notificationUid = BitConverter.ToUInt32(data, 4);

                OnAncsStatusChanged(new AncsStatusEventArgs
                {
                    Status = $"📨 收到通知: Event={eventId}, Category={categoryId}, UID={notificationUid}",
                    IsSuccess = true
                });

                // 只处理娱乐类别（媒体通知）
                if (categoryId == AncsCategoryId.Entertainment)
                {
                    OnAncsStatusChanged(new AncsStatusEventArgs
                    {
                        Status = "🎵 检测到媒体通知，正在获取详细信息...",
                        IsSuccess = true
                    });

                    switch (eventId)
                    {
                        case AncsEventId.NotificationAdded:
                        case AncsEventId.NotificationModified:
                            // 获取通知的详细信息
                            _ = Task.Run(() => GetNotificationDetailsAsync(notificationUid));
                            break;

                        case AncsEventId.NotificationRemoved:
                            OnMediaNotificationRemoved(new MediaNotificationRemovedEventArgs
                            {
                                NotificationUid = notificationUid
                            });
                            OnAncsStatusChanged(new AncsStatusEventArgs
                            {
                                Status = $"🗑️ 媒体通知已移除: {notificationUid}",
                                IsSuccess = true
                            });
                            break;
                    }
                }
                else
                {
                    OnAncsStatusChanged(new AncsStatusEventArgs
                    {
                        Status = $"⏭️ 跳过非媒体通知: {categoryId}",
                        IsSuccess = true
                    });
                }
            }
            catch (Exception ex)
            {
                OnErrorOccurred(new BluetoothServiceErrorEventArgs { ErrorMessage = $"处理通知源数据失败: {ex.Message}" });
                OnAncsStatusChanged(new AncsStatusEventArgs
                {
                    Status = $"❌ 处理通知数据异常: {ex.Message}",
                    IsSuccess = false
                });
            }
        }

        /// <summary>
        /// 获取通知的详细信息
        /// </summary>
        private async Task GetNotificationDetailsAsync(uint notificationUid)
        {
            try
            {
                if (_controlPointCharacteristic == null)
                {
                    OnAncsStatusChanged(new AncsStatusEventArgs
                    {
                        Status = "⚠️ Control Point 特征不可用，无法获取通知详情",
                        IsSuccess = false
                    });
                    return;
                }

                OnAncsStatusChanged(new AncsStatusEventArgs
                {
                    Status = $"🔍 获取通知详情: UID={notificationUid}",
                    IsSuccess = true
                });

                // 构建 GetNotificationAttributes 命令
                using (var writer = new DataWriter())
                {
                    // Command ID: GetNotificationAttributes (0)
                    writer.WriteByte(0);

                    // Notification UID
                    writer.WriteUInt32(notificationUid);

                    // 请求的属性: AppIdentifier, Title, Subtitle, Message
                    var attributes = new[]
                    {
                        (byte)AncsNotificationAttributeId.AppIdentifier,
                        (byte)AncsNotificationAttributeId.Title,
                        (byte)AncsNotificationAttributeId.Subtitle,
                        (byte)AncsNotificationAttributeId.Message
                    };

                    foreach (var attributeId in attributes)
                    {
                        writer.WriteByte(attributeId);
                        // 对于字符串属性，指定最大长度
                        if (attributeId != (byte)AncsNotificationAttributeId.AppIdentifier)
                        {
                            writer.WriteUInt16(256); // 最大 256 字节
                        }
                    }

                    var result = await _controlPointCharacteristic.WriteValueWithResultAsync(
                        writer.DetachBuffer());

                    if (result.Status != GattCommunicationStatus.Success)
                    {
                        string errorDetail = GetDetailedErrorInfo(result.Status, "Control Point");
                        OnErrorOccurred(new BluetoothServiceErrorEventArgs
                        {
                            ErrorMessage = $"获取通知详情失败: {errorDetail}"
                        });
                        OnAncsStatusChanged(new AncsStatusEventArgs
                        {
                            Status = $"❌ 获取通知详情失败: {errorDetail}",
                            IsSuccess = false
                        });
                    }
                    else
                    {
                        OnAncsStatusChanged(new AncsStatusEventArgs
                        {
                            Status = "✅ 通知详情请求已发送",
                            IsSuccess = true
                        });
                    }
                }
            }
            catch (Exception ex)
            {
                OnErrorOccurred(new BluetoothServiceErrorEventArgs { ErrorMessage = $"获取通知详情异常: {ex.Message}" });
                OnAncsStatusChanged(new AncsStatusEventArgs
                {
                    Status = $"❌ 获取通知详情异常: {ex.Message}",
                    IsSuccess = false
                });
            }
        }

        /// <summary>
        /// 处理 Data Source 特征的值变化事件
        /// </summary>
        private void OnDataSourceValueChanged(GattCharacteristic sender, GattValueChangedEventArgs args)
        {
            try
            {
                var data = args.CharacteristicValue.ToArray();
                if (data.Length < 6)
                {
                    OnAncsStatusChanged(new AncsStatusEventArgs
                    {
                        Status = $"⚠️ Data Source 数据长度不足: {data.Length}",
                        IsSuccess = false
                    });
                    return;
                }

                var commandId = data[0];
                var notificationUid = BitConverter.ToUInt32(data, 1);

                OnAncsStatusChanged(new AncsStatusEventArgs
                {
                    Status = $"📊 收到数据源响应: Command={commandId}, UID={notificationUid}, 长度={data.Length}",
                    IsSuccess = true
                });

                // 这里需要实现数据重组逻辑，因为响应可能被分割成多个包
                // 简化处理：直接解析属性
                ParseNotificationAttributes(data, notificationUid);
            }
            catch (Exception ex)
            {
                OnErrorOccurred(new BluetoothServiceErrorEventArgs { ErrorMessage = $"处理数据源数据失败: {ex.Message}" });
                OnAncsStatusChanged(new AncsStatusEventArgs
                {
                    Status = $"❌ 处理数据源数据异常: {ex.Message}",
                    IsSuccess = false
                });
            }
        }

        /// <summary>
        /// 解析通知属性
        /// </summary>
        private void ParseNotificationAttributes(byte[] data, uint notificationUid)
        {
            try
            {
                var mediaInfo = new MediaNotificationInfo
                {
                    NotificationUid = notificationUid,
                    Timestamp = DateTime.Now
                };

                int offset = 5; // 跳过 CommandID 和 NotificationUID

                OnAncsStatusChanged(new AncsStatusEventArgs
                {
                    Status = $"🔍 解析通知属性，数据长度: {data.Length}",
                    IsSuccess = true
                });

                while (offset + 3 <= data.Length) // 至少需要 AttributeID + Length (2 bytes)
                {
                    var attributeId = (AncsNotificationAttributeId)data[offset++];
                    var length = BitConverter.ToUInt16(data, offset);
                    offset += 2;

                    if (length > 0 && offset + length <= data.Length)
                    {
                        var value = System.Text.Encoding.UTF8.GetString(data, offset, length);

                        switch (attributeId)
                        {
                            case AncsNotificationAttributeId.AppIdentifier:
                                mediaInfo.AppIdentifier = value;
                                OnAncsStatusChanged(new AncsStatusEventArgs
                                {
                                    Status = $"📱 应用标识: {value}",
                                    IsSuccess = true
                                });
                                break;
                            case AncsNotificationAttributeId.Title:
                                mediaInfo.Title = value;
                                OnAncsStatusChanged(new AncsStatusEventArgs
                                {
                                    Status = $"🎵 标题: {value}",
                                    IsSuccess = true
                                });
                                break;
                            case AncsNotificationAttributeId.Subtitle:
                                mediaInfo.Subtitle = value;
                                OnAncsStatusChanged(new AncsStatusEventArgs
                                {
                                    Status = $"📝 副标题: {value}",
                                    IsSuccess = true
                                });
                                break;
                            case AncsNotificationAttributeId.Message:
                                mediaInfo.Message = value;
                                OnAncsStatusChanged(new AncsStatusEventArgs
                                {
                                    Status = $"💬 消息: {value}",
                                    IsSuccess = true
                                });
                                break;
                        }

                        offset += length;
                    }
                }

                // 触发媒体通知事件
                if (!string.IsNullOrEmpty(mediaInfo.Title) || !string.IsNullOrEmpty(mediaInfo.Message))
                {
                    OnMediaNotificationReceived(new MediaNotificationEventArgs
                    {
                        MediaInfo = mediaInfo
                    });
                    OnAncsStatusChanged(new AncsStatusEventArgs
                    {
                        Status = $"🎉 媒体通知解析完成: {mediaInfo.Title} - {mediaInfo.Message}",
                        IsSuccess = true
                    });
                }
                else
                {
                    OnAncsStatusChanged(new AncsStatusEventArgs
                    {
                        Status = "⚠️ 媒体通知内容为空",
                        IsSuccess = false
                    });
                }
            }
            catch (Exception ex)
            {
                OnErrorOccurred(new BluetoothServiceErrorEventArgs { ErrorMessage = $"解析通知属性失败: {ex.Message}" });
                OnAncsStatusChanged(new AncsStatusEventArgs
                {
                    Status = $"❌ 解析通知属性异常: {ex.Message}",
                    IsSuccess = false
                });
            }
        }

        /// <summary>
        /// 清理资源
        /// </summary>
        public async Task CleanupAsync()
        {
            OnAncsStatusChanged(new AncsStatusEventArgs
            {
                Status = "正在清理 ANCS 资源...",
                IsSuccess = true
            });

            if (_notificationSourceCharacteristic != null)
            {
                _notificationSourceCharacteristic.ValueChanged -= OnNotificationSourceValueChanged;
                await _notificationSourceCharacteristic.WriteClientCharacteristicConfigurationDescriptorAsync(
                    GattClientCharacteristicConfigurationDescriptorValue.None);
            }

            if (_dataSourceCharacteristic != null)
            {
                _dataSourceCharacteristic.ValueChanged -= OnDataSourceValueChanged;
                await _dataSourceCharacteristic.WriteClientCharacteristicConfigurationDescriptorAsync(
                    GattClientCharacteristicConfigurationDescriptorValue.None);
            }

            _ancsService?.Dispose();
            _connectedDevice?.Dispose();

            _ancsService = null;
            _connectedDevice = null;
            _notificationSourceCharacteristic = null;
            _controlPointCharacteristic = null;
            _dataSourceCharacteristic = null;

            OnAncsStatusChanged(new AncsStatusEventArgs
            {
                Status = "✅ ANCS 资源清理完成",
                IsSuccess = true
            });
        }

        /// <summary>
        /// 输出服务和特征的诊断信息（Debug/AncsStatus）以便排查问题
        /// </summary>
        private async Task DumpServiceDiagnosticsAsync(GattDeviceService service)
        {
            try
            {
                if (service == null)
                {
                    Debug.WriteLine("DumpServiceDiagnostics: service is null");
                    OnAncsStatusChanged(new AncsStatusEventArgs { Status = "诊断: ANCS 服务为空", IsSuccess = false });
                    return;
                }

                var sb = new System.Text.StringBuilder();
                sb.AppendLine($"诊断: Service UUID={service.Uuid}");

                // 尝试列出特征（Uncached）
                GattCharacteristicsResult charsResult = null;
                try
                {
                    charsResult = await service.GetCharacteristicsAsync(BluetoothCacheMode.Uncached);
                }
                catch (Exception ex)
                {
                    sb.AppendLine($"GetCharacteristicsAsync(Uncached) 抛出异常: {ex.Message}");
                    Debug.WriteLine(sb.ToString());
                    OnAncsStatusChanged(new AncsStatusEventArgs { Status = sb.ToString(), IsSuccess = false });
                    return;
                }

                sb.AppendLine($"GetCharacteristicsAsync(Uncached) 状态: {charsResult.Status}");

                if (charsResult.Status == GattCommunicationStatus.Success)
                {
                    foreach (var ch in charsResult.Characteristics)
                    {
                        sb.AppendLine($"Characteristic UUID={ch.Uuid}, Properties={ch.CharacteristicProperties}");
                        // 列出描述符
                        try
                        {
                            var descResult = await ch.GetDescriptorsAsync(BluetoothCacheMode.Uncached);
                            sb.AppendLine($"  Descriptors 状态: {descResult.Status}, Count={descResult.Descriptors.Count}");
                            foreach (var d in descResult.Descriptors)
                            {
                                sb.AppendLine($"    Descriptor UUID={d.Uuid}");
                            }
                        }
                        catch (Exception dex)
                        {
                            sb.AppendLine($"  获取描述符异常: {dex.Message}");
                        }
                    }
                }

                var outStr = sb.ToString();
                Debug.WriteLine(outStr);
                OnAncsStatusChanged(new AncsStatusEventArgs { Status = outStr, IsSuccess = charsResult.Status == GattCommunicationStatus.Success });
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"DumpServiceDiagnosticsAsync 异常: {ex}");
                OnAncsStatusChanged(new AncsStatusEventArgs { Status = $"诊断异常: {ex.Message}", IsSuccess = false });
            }
        }

        #region Event Invokers

        protected virtual void OnServiceDiscoveryStarted()
        {
            ServiceDiscoveryStarted?.Invoke(this, EventArgs.Empty);
        }

        protected virtual void OnServiceFound(ServiceFoundEventArgs e)
        {
            ServiceFound?.Invoke(this, e);
        }

        protected virtual void OnServiceDiscoveryCompleted(ServiceDiscoveryCompletedEventArgs e)
        {
            ServiceDiscoveryCompleted?.Invoke(this, e);
        }

        protected virtual void OnErrorOccurred(BluetoothServiceErrorEventArgs e)
        {
            ErrorOccurred?.Invoke(this, e);
        }

        protected virtual void OnMediaNotificationReceived(MediaNotificationEventArgs e)
        {
            MediaNotificationReceived?.Invoke(this, e);
        }

        protected virtual void OnMediaNotificationRemoved(MediaNotificationRemovedEventArgs e)
        {
            MediaNotificationRemoved?.Invoke(this, e);
        }

        protected virtual void OnUserActionRequired(UserActionRequiredEventArgs e)
        {
            UserActionRequired?.Invoke(this, e);
        }

        protected virtual void OnAncsStatusChanged(AncsStatusEventArgs e)
        {
            AncsStatusChanged?.Invoke(this, e);
        }

        #endregion

        #region Helper Methods and Data Models

        /// <summary>
        /// 一个简单的辅助方法，用于将一些常见的 GATT 服务 UUID 转换为可读的名称。
        /// </summary>
        private string GetKnownServiceName(Guid uuid)
        {
            string fullUuid = uuid.ToString().ToUpperInvariant();

            // 首先检查完整的 UUID（用于 Apple 和其他厂商特定服务）
            var knownFullUuids = new Dictionary<string, string>
            {
                // Apple 服务
                { "7905F431-B5CE-4E99-A40F-4B1E122D00D0", "Apple Notification Center Service (ANCS)" },
                { "D0611E78-BBB4-4591-A5F8-487910AE4366", "Apple Service" },
                { "9FA480E0-4967-4542-9390-D343DC5D04AE", "Apple Service" },
                { "89D3502B-0F36-433A-8EF4-C502AD55F8DC", "Apple Service" },
            };

            if (knownFullUuids.ContainsKey(fullUuid))
            {
                return knownFullUuids[fullUuid];
            }

            // 提取16位短UUID进行匹配。UUID 格式示例: 0000180f-0000-1000-8000-00805f9b34fb
            // 16 位部分位于索引 4 到 7（包含）
            var shortUuid = fullUuid.Substring(4, 4);

            return shortUuid switch
            {
                "1800" => "Generic Access",
                "1801" => "Generic Attribute",
                "1802" => "Immediate Alert",
                "1803" => "Link Loss",
                "1804" => "Tx Power",
                "1805" => "Current Time Service",
                "1806" => "Reference Time Update",
                "1807" => "Next DST Change",
                "1808" => "Glucose",
                "1809" => "Health Thermometer",
                "180A" => "Device Information",
                "180D" => "Heart Rate",
                "180E" => "Phone Alert Status",
                "180F" => "Battery Service",
                "1810" => "Blood Pressure",
                "1811" => "Alert Notification",
                "1812" => "Human Interface Device (HID)",
                "1813" => "Scan Parameters",
                "1814" => "Running Speed and Cadence",
                "1815" => "Automation IO",
                "1816" => "Cycling Speed and Cadence",
                "1818" => "Cycling Power",
                "1819" => "Location and Navigation",
                "181A" => "Environmental Sensing",
                "181B" => "Body Composition",
                "181C" => "User Data",
                "181D" => "Weight Scale",
                "181E" => "Bond Management",
                "181F" => "Battery Management",
                "1820" => "Pulse Oximeter",
                "1821" => "HTTP Proxy",
                "1822" => "Transport Discovery",
                "1823" => "Object Transfer",
                "1824" => "Fitness Machine",
                "1825" => "Mesh Provisioning",
                "1826" => "Mesh Proxy",
                "1827" => "Reconnection Configuration",
                "1828" => "Insulin Delivery",
                "1829" => "Binary Sensor",
                "182A" => "Emergency Configuration",
                "182B" => "Authorization Control",
                "182C" => "Physical Activity Monitor",
                "182D" => "Elapsed Time",
                "182E" => "Generic Health Sensor",
                "182F" => "Audio Input Control",
                "1830" => "Volume Control",
                "1831" => "Volume Offset Control",
                "1832" => "Coordinated Set Identification",
                "1833" => "Device Time",
                "1834" => "Media Control",
                "1835" => "Generic Media Control",
                "1836" => "Constant Tone Extension",
                "1837" => "Telephone Bearer",
                "1838" => "Generic Telephone Bearer",
                "1839" => "Microphone Control",
                "183A" => "Audio Stream Control",
                "183B" => "Broadcast Audio Scan",
                "183C" => "Published Audio Capabilities",
                "183D" => "Basic Audio Announcement",
                "183E" => "Broadcast Audio Announcement",
                "183F" => "Common Audio",
                "1840" => "Hearing Access",
                "1841" => "Telephony and Media Audio",
                "1842" => "Public Broadcast Announcement",
                "1843" => "Electronic Shelf Label",
                "1844" => "Generic Sensor",
                "1845" => "Motion Sensation",

                // 其他常见短 UUID
                "FE59" => "Eddystone",
                "FEF5" => "Bluetooth SIG",
                "FEF6" => "Bluetooth SIG",
                "FEF7" => "Bluetooth SIG",
                "FEF8" => "Bluetooth SIG",
                "FEF9" => "Bluetooth SIG",
                "FEFA" => "Bluetooth SIG",
                "FEFB" => "Bluetooth SIG",
                "FEFC" => "Bluetooth SIG",
                "FEFD" => "Bluetooth SIG",
                "FEFE" => "Bluetooth SIG",
                "FEFF" => "Bluetooth SIG",

                _ => string.Empty, // 未知服务
            };
        }

        #endregion
    }

    #region Data Models and Event Args

    /// <summary>
    /// 用于在 ListView 中显示信息的简单数据模型。
    /// </summary>
    public class BluetoothServiceInfo
    {
        public string DeviceName { get; set; } = string.Empty;
        public Guid ServiceUuid { get; set; }
        public string ServiceName { get; set; } = string.Empty;
        // 为了方便在 XAML 中显示，可以添加一个格式化的字符串属性
        public string ServiceUuidString => ServiceUuid.ToString();
    }

    /// <summary>
    /// 服务发现完成事件的参数。
    /// </summary>
    public class ServiceDiscoveryCompletedEventArgs : EventArgs
    {
        public ObservableCollection<BluetoothServiceInfo> Services { get; set; } = new();
    }

    /// <summary>
    /// 发现新服务事件的参数。
    /// </summary>
    public class ServiceFoundEventArgs : EventArgs
    {
        public BluetoothServiceInfo ServiceInfo { get; set; } = new();
    }

    /// <summary>
    /// 蓝牙服务错误事件的参数。
    /// </summary>
    public class BluetoothServiceErrorEventArgs : EventArgs
    {
        public string ErrorMessage { get; set; } = string.Empty;
    }

    /// <summary>
    /// 媒体通知信息
    /// </summary>
    public class MediaNotificationInfo
    {
        public uint NotificationUid { get; set; }
        public string AppIdentifier { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Subtitle { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
        public DateTime Timestamp { get; set; }

        public override string ToString()
        {
            return $"媒体通知: {Title} - {Message} (来自: {AppIdentifier})";
        }
    }

    /// <summary>
    /// 媒体通知事件参数
    /// </summary>
    public class MediaNotificationEventArgs : EventArgs
    {
        public MediaNotificationInfo MediaInfo { get; set; } = new();
    }

    /// <summary>
    /// 媒体通知移除事件参数
    /// </summary>
    public class MediaNotificationRemovedEventArgs : EventArgs
    {
        public uint NotificationUid { get; set; }
    }

    /// <summary>
    /// 用户操作要求事件参数
    /// </summary>
    public class UserActionRequiredEventArgs : EventArgs
    {
        public string Message { get; set; } = string.Empty;
        public UserActionType ActionType { get; set; }
    }

    /// <summary>
    /// ANCS 状态事件参数
    /// </summary>
    public class AncsStatusEventArgs : EventArgs
    {
        public string Status { get; set; } = string.Empty;
        public bool IsSuccess { get; set; }
    }

    /// <summary>
    /// 用户操作类型
    /// </summary>
    public enum UserActionType
    {
        ConnectDevice,
        PairDevice,
        GrantPermission,
        CheckDevice
    }

    #endregion
}