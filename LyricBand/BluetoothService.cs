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
using static LyricBand.Services.BluetoothService;

namespace LyricBand.Services
{
    /// <summary>
    /// 提供蓝牙设备发现和 Apple Media Service 功能的服务类。
    /// </summary>
    public class BluetoothService
    {
        private BluetoothLEDevice _connectedDevice;
        private GattDeviceService _amsService;
        private GattCharacteristic _remoteCommandCharacteristic;
        private GattCharacteristic _entityUpdateCharacteristic;
        private GattCharacteristic _entityAttributeCharacteristic;
        private List<DeviceInformation> allDeviceInfos;

        // AMS 相关的常量和状态
        private const string AMS_SERVICE_UUID = "89D3502B-0F36-433A-8EF4-C502AD55F8DC";
        private const string REMOTE_COMMAND_UUID = "9B3C81D8-57B1-4A8A-B8DF-0E56F7CA51C2";
        private const string ENTITY_UPDATE_UUID = "2F7CABCE-808D-411F-9A0C-BB92BA96C102";
        private const string ENTITY_ATTRIBUTE_UUID = "C6B2F38C-23AB-46D8-A6AB-A3A870BBD5D7";

        // AMS 实体 ID
        private enum AmsEntityId : byte
        {
            Player = 0,
            Queue = 1,
            Track = 2
        }

        // AMS 播放器属性 ID
        private enum AmsPlayerAttributeId : byte
        {
            Name = 0,
            PlaybackInfo = 1,
            Volume = 2
        }

        // AMS 队列属性 ID
        private enum AmsQueueAttributeId : byte
        {
            Index = 0,
            Count = 1,
            ShuffleMode = 2,
            RepeatMode = 3
        }

        // AMS 曲目属性 ID
        private enum AmsTrackAttributeId : byte
        {
            Artist = 0,
            Album = 1,
            Title = 2,
            Duration = 3
        }

        // AMS 远程命令 ID
        private enum AmsRemoteCommandId : byte
        {
            Play = 0,
            Pause = 1,
            TogglePlayPause = 2,
            NextTrack = 3,
            PreviousTrack = 4,
            VolumeUp = 5,
            VolumeDown = 6,
            AdvanceRepeatMode = 7,
            AdvanceShuffleMode = 8,
            SkipForward = 9,
            SkipBackward = 10,
            LikeTrack = 11,
            DislikeTrack = 12,
            BookmarkTrack = 13
        }

        // 播放状态
        public enum PlaybackState : byte
        {
            Paused = 0,
            Playing = 1,
            Rewinding = 2,
            FastForwarding = 3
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
        /// 当接收到媒体信息更新时触发的事件
        /// </summary>
        public event EventHandler<MediaInfoUpdatedEventArgs>? MediaInfoUpdated;

        /// <summary>
        /// 当播放状态变化时触发的事件
        /// </summary>
        public event EventHandler<PlaybackStateChangedEventArgs>? PlaybackStateChanged;

        /// <summary>
        /// 当需要用户操作时触发的事件（如配对授权）
        /// </summary>
        public event EventHandler<UserActionRequiredEventArgs>? UserActionRequired;

        /// <summary>
        /// 当 AMS 状态变化时触发的事件
        /// </summary>
        public event EventHandler<AmsStatusEventArgs>? AmsStatusChanged;

        // 当前媒体信息状态
        private MediaPlayerInfo _currentPlayerInfo = new();
        private MediaQueueInfo _currentQueueInfo = new();
        private MediaTrackInfo _currentTrackInfo = new();

        /// <summary>
        /// 获取当前媒体播放器信息
        /// </summary>
        public MediaPlayerInfo CurrentPlayerInfo => _currentPlayerInfo;

        /// <summary>
        /// 获取当前媒体队列信息
        /// </summary>
        public MediaQueueInfo CurrentQueueInfo => _currentQueueInfo;

        /// <summary>
        /// 获取当前媒体曲目信息
        /// </summary>
        public MediaTrackInfo CurrentTrackInfo => _currentTrackInfo;

        /// <summary>
        /// 检查是否已连接到 AMS 服务
        /// </summary>
        public bool IsConnected => _amsService != null && _connectedDevice != null;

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

                OnAmsStatusChanged(new AmsStatusEventArgs
                {
                    Status = $"找到 {pairedDevices.Count} 个已配对的设备",
                    IsSuccess = true
                });

                // 策略3: 查找所有蓝牙 LE 设备
                var allBLEDevices = await DeviceInformation.FindAllAsync(
                    BluetoothLEDevice.GetDeviceSelector()
                );

                OnAmsStatusChanged(new AmsStatusEventArgs
                {
                    Status = $"总共找到 {allBLEDevices.Count} 个蓝牙 LE 设备",
                    IsSuccess = true
                });

                // 合并所有设备，去除重复
                allDeviceInfos = new List<DeviceInformation>();
                allDeviceInfos.AddRange(connectedDevices);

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

                OnAmsStatusChanged(new AmsStatusEventArgs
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

                // 遍历设备并获取服务
                foreach (var deviceInfo in allDeviceInfos)
                {
                    OnAmsStatusChanged(new AmsStatusEventArgs
                    {
                        Status = $"正在连接设备: {deviceInfo.Name}",
                        IsSuccess = true
                    });

                    var bluetoothLeDevice = await BluetoothLEDevice.FromIdAsync(deviceInfo.Id);
                    if (bluetoothLeDevice == null)
                    {
                        OnAmsStatusChanged(new AmsStatusEventArgs
                        {
                            Status = $"无法连接到设备: {deviceInfo.Name}",
                            IsSuccess = false
                        });
                        continue;
                    }

                    var gattServicesResult = await bluetoothLeDevice.GetGattServicesAsync();

                    if (gattServicesResult.Status == GattCommunicationStatus.Success)
                    {
                        OnAmsStatusChanged(new AmsStatusEventArgs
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
                            OnServiceFound(new ServiceFoundEventArgs { ServiceInfo = serviceInfo });

                            // 记录 AMS 服务发现
                            if (service.Uuid == Guid.Parse(AMS_SERVICE_UUID))
                            {
                                OnAmsStatusChanged(new AmsStatusEventArgs
                                {
                                    Status = "✅ 发现 AMS 服务！设备支持 Apple Media Service",
                                    IsSuccess = true
                                });
                            }
                        }
                    }
                    else
                    {
                        OnAmsStatusChanged(new AmsStatusEventArgs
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
        /// 初始化 AMS 客户端并开始监听媒体信息
        /// </summary>
        public async Task<bool> InitializeAmsForMediaControlAsync(string deviceId = null)
        {
            const int maxRetries = 2;

            for (int attempt = 1; attempt <= maxRetries; attempt++)
            {
                try
                {
                    OnAmsStatusChanged(new AmsStatusEventArgs
                    {
                        Status = $"开始初始化 AMS 服务... (尝试 {attempt}/{maxRetries})",
                        IsSuccess = true
                    });

                    // 如果没有指定设备ID，尝试获取第一个已连接的设备
                    if (string.IsNullOrEmpty(deviceId))
                    {
                        if (allDeviceInfos == null || allDeviceInfos.Count == 0)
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
                        OnAmsStatusChanged(new AmsStatusEventArgs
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
                            OnErrorOccurred(new BluetoothServiceErrorEventArgs { ErrorMessage = "设备未配对或配对失败，无法继续获取 AMS 特征" });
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

                    // 获取 AMS 服务
                    var servicesResult = await _connectedDevice.GetGattServicesAsync();
                    if (servicesResult.Status != GattCommunicationStatus.Success)
                    {
                        OnErrorOccurred(new BluetoothServiceErrorEventArgs { ErrorMessage = "无法获取设备服务" });
                        return false;
                    }

                    _amsService = servicesResult.Services.FirstOrDefault(
                        s => s.Uuid == Guid.Parse(AMS_SERVICE_UUID)
                    );

                    if (_amsService == null)
                    {
                        OnErrorOccurred(new BluetoothServiceErrorEventArgs { ErrorMessage = "设备不支持 AMS 服务" });
                        OnUserActionRequired(new UserActionRequiredEventArgs
                        {
                            Message = "当前设备不支持 Apple Media Service。请确保连接的是 iOS 设备",
                            ActionType = UserActionType.CheckDevice
                        });
                        return false;
                    }

                    OnAmsStatusChanged(new AmsStatusEventArgs
                    {
                        Status = "✅ 发现 AMS 服务",
                        IsSuccess = true
                    });

                    // 获取 AMS 特征
                    var characteristicsResult = await _amsService.GetCharacteristicsAsync();
                    if (characteristicsResult.Status != GattCommunicationStatus.Success)
                    {
                        var msg = $"首次获取 AMS 特征失败: {characteristicsResult.Status}，尝试使用 Uncached 重试";
                        OnAmsStatusChanged(new AmsStatusEventArgs { Status = msg, IsSuccess = false });
                        Debug.WriteLine(msg);

                        // 重试（强制不使用缓存）
                        try
                        {
                            characteristicsResult = await _amsService.GetCharacteristicsAsync(BluetoothCacheMode.Uncached);
                            Debug.WriteLine($"Uncached GetCharacteristicsAsync 状态: {characteristicsResult.Status}");
                        }
                        catch (Exception ex)
                        {
                            Debug.WriteLine($"Uncached 获取 AMS 特征异常: {ex}");
                            OnErrorOccurred(new BluetoothServiceErrorEventArgs { ErrorMessage = $"无法获取 AMS 特征 (Uncached 异常): {ex.Message}" });
                            return false;
                        }
                    }

                    if (characteristicsResult.Status != GattCommunicationStatus.Success)
                    {
                        OnErrorOccurred(new BluetoothServiceErrorEventArgs { ErrorMessage = $"无法获取 AMS 特征: {characteristicsResult.Status}" });
                        return false;
                    }

                    _remoteCommandCharacteristic = characteristicsResult.Characteristics
                        .FirstOrDefault(c => c.Uuid == Guid.Parse(REMOTE_COMMAND_UUID));
                    _entityUpdateCharacteristic = characteristicsResult.Characteristics
                        .FirstOrDefault(c => c.Uuid == Guid.Parse(ENTITY_UPDATE_UUID));
                    _entityAttributeCharacteristic = characteristicsResult.Characteristics
                        .FirstOrDefault(c => c.Uuid == Guid.Parse(ENTITY_ATTRIBUTE_UUID));

                    // 记录特征发现状态
                    OnAmsStatusChanged(new AmsStatusEventArgs
                    {
                        Status = $"发现 AMS 特征 - Remote Command: {_remoteCommandCharacteristic != null}, Entity Update: {_entityUpdateCharacteristic != null}, Entity Attribute: {_entityAttributeCharacteristic != null}",
                        IsSuccess = true
                    });

                    if (_entityUpdateCharacteristic == null)
                    {
                        var err = "缺少 Entity Update 特征，无法订阅媒体信息更新";
                        OnErrorOccurred(new BluetoothServiceErrorEventArgs { ErrorMessage = err });
                        Debug.WriteLine(err);
                        return false;
                    }

                    // 检查特征属性
                    CheckAmsCharacteristicProperties();

                    // 订阅 Entity Update 通知（必须先订阅才能写入）
                    OnAmsStatusChanged(new AmsStatusEventArgs
                    {
                        Status = "正在订阅 Entity Update 通知...",
                        IsSuccess = true
                    });

                    var status = await _entityUpdateCharacteristic.WriteClientCharacteristicConfigurationDescriptorAsync(
                        GattClientCharacteristicConfigurationDescriptorValue.Notify);

                    if (status != GattCommunicationStatus.Success)
                    {
                        string errorDetail = GetDetailedErrorInfo(status, "Entity Update");
                        OnErrorOccurred(new BluetoothServiceErrorEventArgs { ErrorMessage = $"无法订阅 Entity Update 通知: {errorDetail}" });
                        return false;
                    }

                    _entityUpdateCharacteristic.ValueChanged += OnEntityUpdateValueChanged;

                    OnAmsStatusChanged(new AmsStatusEventArgs
                    {
                        Status = "✅ Entity Update 订阅成功",
                        IsSuccess = true
                    });

                    // 订阅我们关心的媒体属性
                    await SubscribeToMediaAttributes();

                    OnAmsStatusChanged(new AmsStatusEventArgs
                    {
                        Status = "🎉 AMS 初始化完成！现在可以接收媒体信息和控制播放",
                        IsSuccess = true
                    });

                    return true;
                }
                catch (OperationCanceledException ex)
                {
                    Debug.WriteLine($"初始化 AMS 尝试 {attempt} 被取消: {ex.Message}");

                    if (attempt == maxRetries)
                    {
                        OnErrorOccurred(new BluetoothServiceErrorEventArgs { ErrorMessage = "AMS 初始化操作超时" });
                        OnAmsStatusChanged(new AmsStatusEventArgs
                        {
                            Status = $"❌ AMS 初始化超时，请检查设备连接",
                            IsSuccess = false
                        });
                        return false;
                    }

                    await Task.Delay(1000 * attempt);
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"初始化 AMS 尝试 {attempt} 失败: {ex}");

                    if (attempt == maxRetries)
                    {
                        OnErrorOccurred(new BluetoothServiceErrorEventArgs { ErrorMessage = $"初始化 AMS 失败: {ex.Message}" });
                        OnAmsStatusChanged(new AmsStatusEventArgs
                        {
                            Status = $"❌ AMS 初始化异常: {ex.Message}",
                            IsSuccess = false
                        });
                        return false;
                    }

                    await Task.Delay(1000 * attempt);
                }
            }

            return false;
        }

        /// <summary>
        /// 订阅关心的媒体属性
        /// </summary>
        private async Task SubscribeToMediaAttributes()
        {
            try
            {
                // 订阅播放器属性：名称、播放状态、音量
                await SubscribeToEntityAttributes(AmsEntityId.Player, new byte[]
                {
                    (byte)AmsPlayerAttributeId.Name,
                    (byte)AmsPlayerAttributeId.PlaybackInfo,
                    (byte)AmsPlayerAttributeId.Volume
                });

                // 订阅队列属性：当前索引、总数、随机模式、重复模式
                await SubscribeToEntityAttributes(AmsEntityId.Queue, new byte[]
                {
                    (byte)AmsQueueAttributeId.Index,
                    (byte)AmsQueueAttributeId.Count,
                    (byte)AmsQueueAttributeId.ShuffleMode,
                    (byte)AmsQueueAttributeId.RepeatMode
                });

                // 订阅曲目属性：艺术家、专辑、标题、时长
                await SubscribeToEntityAttributes(AmsEntityId.Track, new byte[]
                {
                    (byte)AmsTrackAttributeId.Artist,
                    (byte)AmsTrackAttributeId.Album,
                    (byte)AmsTrackAttributeId.Title,
                    (byte)AmsTrackAttributeId.Duration
                });

                OnAmsStatusChanged(new AmsStatusEventArgs
                {
                    Status = "✅ 已订阅所有媒体属性",
                    IsSuccess = true
                });
            }
            catch (Exception ex)
            {
                OnErrorOccurred(new BluetoothServiceErrorEventArgs { ErrorMessage = $"订阅媒体属性失败: {ex.Message}" });
            }
        }

        /// <summary>
        /// 订阅特定实体的属性
        /// </summary>
        private async Task SubscribeToEntityAttributes(AmsEntityId entityId, byte[] attributeIds)
        {
            if (_entityUpdateCharacteristic == null) return;

            using var writer = new DataWriter();
            writer.WriteByte((byte)entityId);
            foreach (var attributeId in attributeIds)
            {
                writer.WriteByte(attributeId);
            }

            var result = await _entityUpdateCharacteristic.WriteValueWithResultAsync(writer.DetachBuffer());
            if (result.Status != GattCommunicationStatus.Success)
            {
                throw new Exception($"写入 Entity Update 失败: {result.Status}");
            }
        }

        /// <summary>
        /// 处理 Entity Update 特征的值变化事件
        /// </summary>
        private void OnEntityUpdateValueChanged(GattCharacteristic sender, GattValueChangedEventArgs args)
        {
            try
            {
                var data = args.CharacteristicValue.ToArray();
                if (data.Length < 4) // 至少需要 EntityID + AttributeID + Flags
                {
                    OnAmsStatusChanged(new AmsStatusEventArgs
                    {
                        Status = $"⚠️ Entity Update 数据长度不足: {data.Length}",
                        IsSuccess = false
                    });
                    return;
                }

                var entityId = (AmsEntityId)data[0];
                var attributeId = data[1];
                var flags = data[2];
                var valueData = data.Skip(3).ToArray();

                var valueString = System.Text.Encoding.UTF8.GetString(valueData, 0, valueData.Length);
                var isTruncated = (flags & 0x01) != 0; // 检查截断标志

                OnAmsStatusChanged(new AmsStatusEventArgs
                {
                    Status = $"📊 实体更新: {entityId}.{attributeId} = '{valueString}' {(isTruncated ? "(截断)" : "")}",
                    IsSuccess = true
                });

                // 更新相应的媒体信息
                UpdateMediaInfo(entityId, attributeId, valueString, isTruncated);

                // 如果数据被截断，获取完整值
                if (isTruncated)
                {
                    _ = Task.Run(() => GetFullAttributeValueAsync(entityId, attributeId));
                }
            }
            catch (Exception ex)
            {
                OnErrorOccurred(new BluetoothServiceErrorEventArgs { ErrorMessage = $"处理实体更新数据失败: {ex.Message}" });
            }
        }

        /// <summary>
        /// 更新媒体信息
        /// </summary>
        private void UpdateMediaInfo(AmsEntityId entityId, byte attributeId, string value, bool isTruncated)
        {
            bool changed = false;

            switch (entityId)
            {
                case AmsEntityId.Player:
                    changed = UpdatePlayerInfo((AmsPlayerAttributeId)attributeId, value);
                    break;
                case AmsEntityId.Queue:
                    changed = UpdateQueueInfo((AmsQueueAttributeId)attributeId, value);
                    break;
                case AmsEntityId.Track:
                    changed = UpdateTrackInfo((AmsTrackAttributeId)attributeId, value);
                    break;
            }

            if (changed)
            {
                OnMediaInfoUpdated(new MediaInfoUpdatedEventArgs
                {
                    PlayerInfo = _currentPlayerInfo,
                    QueueInfo = _currentQueueInfo,
                    TrackInfo = _currentTrackInfo
                });
            }
        }

        /// <summary>
        /// 更新播放器信息
        /// </summary>
        private bool UpdatePlayerInfo(AmsPlayerAttributeId attributeId, string value)
        {
            bool changed = false;

            switch (attributeId)
            {
                case AmsPlayerAttributeId.Name:
                    if (_currentPlayerInfo.Name != value)
                    {
                        _currentPlayerInfo.Name = value;
                        changed = true;
                    }
                    break;
                case AmsPlayerAttributeId.PlaybackInfo:
                    if (byte.TryParse(value, out byte playbackState) &&
                        _currentPlayerInfo.PlaybackState != (PlaybackState)playbackState)
                    {
                        var oldState = _currentPlayerInfo.PlaybackState;
                        _currentPlayerInfo.PlaybackState = (PlaybackState)playbackState;
                        changed = true;

                        // 触发播放状态变化事件
                        OnPlaybackStateChanged(new PlaybackStateChangedEventArgs
                        {
                            OldState = oldState,
                            NewState = _currentPlayerInfo.PlaybackState
                        });
                    }
                    break;
                case AmsPlayerAttributeId.Volume:
                    if (float.TryParse(value, out float volume) &&
                        Math.Abs(_currentPlayerInfo.Volume - volume) > 0.01f)
                    {
                        _currentPlayerInfo.Volume = volume;
                        changed = true;
                    }
                    break;
            }

            return changed;
        }

        /// <summary>
        /// 更新队列信息
        /// </summary>
        private bool UpdateQueueInfo(AmsQueueAttributeId attributeId, string value)
        {
            bool changed = false;

            switch (attributeId)
            {
                case AmsQueueAttributeId.Index:
                    if (int.TryParse(value, out int index) && _currentQueueInfo.CurrentIndex != index)
                    {
                        _currentQueueInfo.CurrentIndex = index;
                        changed = true;
                    }
                    break;
                case AmsQueueAttributeId.Count:
                    if (int.TryParse(value, out int count) && _currentQueueInfo.TotalCount != count)
                    {
                        _currentQueueInfo.TotalCount = count;
                        changed = true;
                    }
                    break;
                case AmsQueueAttributeId.ShuffleMode:
                    if (byte.TryParse(value, out byte shuffleMode) && _currentQueueInfo.ShuffleMode != shuffleMode)
                    {
                        _currentQueueInfo.ShuffleMode = shuffleMode;
                        changed = true;
                    }
                    break;
                case AmsQueueAttributeId.RepeatMode:
                    if (byte.TryParse(value, out byte repeatMode) && _currentQueueInfo.RepeatMode != repeatMode)
                    {
                        _currentQueueInfo.RepeatMode = repeatMode;
                        changed = true;
                    }
                    break;
            }

            return changed;
        }

        /// <summary>
        /// 更新曲目信息
        /// </summary>
        private bool UpdateTrackInfo(AmsTrackAttributeId attributeId, string value)
        {
            bool changed = false;

            switch (attributeId)
            {
                case AmsTrackAttributeId.Artist:
                    if (_currentTrackInfo.Artist != value)
                    {
                        _currentTrackInfo.Artist = value;
                        changed = true;
                    }
                    break;
                case AmsTrackAttributeId.Album:
                    if (_currentTrackInfo.Album != value)
                    {
                        _currentTrackInfo.Album = value;
                        changed = true;
                    }
                    break;
                case AmsTrackAttributeId.Title:
                    if (_currentTrackInfo.Title != value)
                    {
                        _currentTrackInfo.Title = value;
                        changed = true;
                    }
                    break;
                case AmsTrackAttributeId.Duration:
                    if (float.TryParse(value, out float duration) &&
                        Math.Abs(_currentTrackInfo.Duration - duration) > 0.01f)
                    {
                        _currentTrackInfo.Duration = duration;
                        changed = true;
                    }
                    break;
            }

            return changed;
        }

        /// <summary>
        /// 获取完整属性值（用于处理截断的数据）
        /// </summary>
        private async Task GetFullAttributeValueAsync(AmsEntityId entityId, byte attributeId)
        {
            try
            {
                if (_entityAttributeCharacteristic == null) return;

                using var writer = new DataWriter();
                writer.WriteByte((byte)entityId);
                writer.WriteByte(attributeId);

                var result = await _entityAttributeCharacteristic.WriteValueWithResultAsync(writer.DetachBuffer());
                if (result.Status == GattCommunicationStatus.Success)
                {
                    // 写入成功后读取特征值
                    var readResult = await _entityAttributeCharacteristic.ReadValueAsync();
                    if (readResult.Status == GattCommunicationStatus.Success)
                    {
                        var fullValue = System.Text.Encoding.UTF8.GetString(
                            readResult.Value.ToArray(), 0, (int)readResult.Value.Length);

                        OnAmsStatusChanged(new AmsStatusEventArgs
                        {
                            Status = $"📖 完整属性值: {entityId}.{attributeId} = '{fullValue}'",
                            IsSuccess = true
                        });

                        // 使用完整值更新媒体信息
                        UpdateMediaInfo(entityId, attributeId, fullValue, false);
                    }
                }
            }
            catch (Exception ex)
            {
                OnErrorOccurred(new BluetoothServiceErrorEventArgs { ErrorMessage = $"获取完整属性值失败: {ex.Message}" });
            }
        }

        #region 媒体控制方法

        /// <summary>
        /// 发送播放命令
        /// </summary>
        public async Task<bool> PlayAsync()
        {
            return await SendRemoteCommandAsync(AmsRemoteCommandId.Play);
        }

        /// <summary>
        /// 发送暂停命令
        /// </summary>
        public async Task<bool> PauseAsync()
        {
            return await SendRemoteCommandAsync(AmsRemoteCommandId.Pause);
        }

        /// <summary>
        /// 发送播放/暂停切换命令
        /// </summary>
        public async Task<bool> TogglePlayPauseAsync()
        {
            return await SendRemoteCommandAsync(AmsRemoteCommandId.TogglePlayPause);
        }

        /// <summary>
        /// 发送下一曲命令
        /// </summary>
        public async Task<bool> NextTrackAsync()
        {
            return await SendRemoteCommandAsync(AmsRemoteCommandId.NextTrack);
        }

        /// <summary>
        /// 发送上一曲命令
        /// </summary>
        public async Task<bool> PreviousTrackAsync()
        {
            return await SendRemoteCommandAsync(AmsRemoteCommandId.PreviousTrack);
        }

        /// <summary>
        /// 发送增加音量命令
        /// </summary>
        public async Task<bool> VolumeUpAsync()
        {
            return await SendRemoteCommandAsync(AmsRemoteCommandId.VolumeUp);
        }

        /// <summary>
        /// 发送减少音量命令
        /// </summary>
        public async Task<bool> VolumeDownAsync()
        {
            return await SendRemoteCommandAsync(AmsRemoteCommandId.VolumeDown);
        }

        /// <summary>
        /// 发送切换随机模式命令
        /// </summary>
        public async Task<bool> AdvanceShuffleModeAsync()
        {
            return await SendRemoteCommandAsync(AmsRemoteCommandId.AdvanceShuffleMode);
        }

        /// <summary>
        /// 发送切换重复模式命令
        /// </summary>
        public async Task<bool> AdvanceRepeatModeAsync()
        {
            return await SendRemoteCommandAsync(AmsRemoteCommandId.AdvanceRepeatMode);
        }

        /// <summary>
        /// 发送远程命令
        /// </summary>
        private async Task<bool> SendRemoteCommandAsync(AmsRemoteCommandId command)
        {
            try
            {
                if (_remoteCommandCharacteristic == null)
                {
                    OnErrorOccurred(new BluetoothServiceErrorEventArgs { ErrorMessage = "Remote Command 特征不可用" });
                    return false;
                }

                using var writer = new DataWriter();
                writer.WriteByte((byte)command);

                var result = await _remoteCommandCharacteristic.WriteValueWithResultAsync(writer.DetachBuffer());

                if (result.Status == GattCommunicationStatus.Success)
                {
                    OnAmsStatusChanged(new AmsStatusEventArgs
                    {
                        Status = $"✅ 发送命令成功: {command}",
                        IsSuccess = true
                    });
                    return true;
                }
                else
                {
                    OnErrorOccurred(new BluetoothServiceErrorEventArgs { ErrorMessage = $"发送命令失败: {result.Status}" });
                    return false;
                }
            }
            catch (Exception ex)
            {
                OnErrorOccurred(new BluetoothServiceErrorEventArgs { ErrorMessage = $"发送命令异常: {ex.Message}" });
                return false;
            }
        }

        #endregion

        #region 辅助方法

        /// <summary>
        /// 带超时的设备配对检查
        /// </summary>
        private async Task<bool> EnsureDevicePairedAsyncWithTimeout(string deviceId, CancellationToken cancellationToken = default)
        {
            try
            {
                var deviceInfo = await DeviceInformation.CreateFromIdAsync(deviceId);
                if (deviceInfo == null) return false;

                if (deviceInfo.Pairing.IsPaired)
                {
                    Debug.WriteLine($"设备已配对: {deviceInfo.Name}");
                    return true;
                }

                if (!deviceInfo.Pairing.CanPair)
                {
                    Debug.WriteLine($"设备不可配对: {deviceInfo.Name}");
                    return false;
                }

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
        /// 确保指定设备已配对
        /// </summary>
        private async Task<bool> EnsureDevicePairedAsync(string deviceId)
        {
            try
            {
                var deviceInfo = await DeviceInformation.CreateFromIdAsync(deviceId);
                if (deviceInfo == null) return false;

                if (deviceInfo.Pairing.IsPaired)
                {
                    Debug.WriteLine($"设备已配对: {deviceInfo.Name}");
                    return true;
                }

                if (!deviceInfo.Pairing.CanPair)
                {
                    Debug.WriteLine($"设备不可配对: {deviceInfo.Name}");
                    return false;
                }

                OnUserActionRequired(new UserActionRequiredEventArgs
                {
                    Message = "应用将发起系统配对请求，请在设备上确认配对",
                    ActionType = UserActionType.PairDevice
                });

                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                var pairResult = await deviceInfo.Pairing.PairAsync();

                Debug.WriteLine($"PairAsync 状态: {pairResult.Status}");

                if (pairResult.Status == DevicePairingResultStatus.Paired ||
                    pairResult.Status == DevicePairingResultStatus.AlreadyPaired)
                {
                    return true;
                }

                OnUserActionRequired(new UserActionRequiredEventArgs
                {
                    Message = $"配对失败: {pairResult.Status}。请在设备上接受配对请求",
                    ActionType = UserActionType.GrantPermission
                });

                return false;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"EnsureDevicePairedAsync 异常: {ex}");
                return false;
            }
        }

        /// <summary>
        /// 检查 AMS 特征属性
        /// </summary>
        private void CheckAmsCharacteristicProperties()
        {
            try
            {
                if (_remoteCommandCharacteristic != null)
                {
                    OnAmsStatusChanged(new AmsStatusEventArgs
                    {
                        Status = $"Remote Command 属性: {_remoteCommandCharacteristic.CharacteristicProperties}",
                        IsSuccess = true
                    });
                }

                if (_entityUpdateCharacteristic != null)
                {
                    OnAmsStatusChanged(new AmsStatusEventArgs
                    {
                        Status = $"Entity Update 属性: {_entityUpdateCharacteristic.CharacteristicProperties}",
                        IsSuccess = true
                    });
                }

                if (_entityAttributeCharacteristic != null)
                {
                    OnAmsStatusChanged(new AmsStatusEventArgs
                    {
                        Status = $"Entity Attribute 属性: {_entityAttributeCharacteristic.CharacteristicProperties}",
                        IsSuccess = true
                    });
                }
            }
            catch (Exception ex)
            {
                OnAmsStatusChanged(new AmsStatusEventArgs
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
        /// 清理资源
        /// </summary>
        public async Task CleanupAsync()
        {
            OnAmsStatusChanged(new AmsStatusEventArgs
            {
                Status = "正在清理 AMS 资源...",
                IsSuccess = true
            });

            if (_entityUpdateCharacteristic != null)
            {
                _entityUpdateCharacteristic.ValueChanged -= OnEntityUpdateValueChanged;
                await _entityUpdateCharacteristic.WriteClientCharacteristicConfigurationDescriptorAsync(
                    GattClientCharacteristicConfigurationDescriptorValue.None);
            }

            _amsService?.Dispose();
            _connectedDevice?.Dispose();

            _amsService = null;
            _connectedDevice = null;
            _remoteCommandCharacteristic = null;
            _entityUpdateCharacteristic = null;
            _entityAttributeCharacteristic = null;

            // 重置媒体信息
            _currentPlayerInfo = new MediaPlayerInfo();
            _currentQueueInfo = new MediaQueueInfo();
            _currentTrackInfo = new MediaTrackInfo();

            OnAmsStatusChanged(new AmsStatusEventArgs
            {
                Status = "✅ AMS 资源清理完成",
                IsSuccess = true
            });
        }

        #endregion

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

        protected virtual void OnMediaInfoUpdated(MediaInfoUpdatedEventArgs e)
        {
            MediaInfoUpdated?.Invoke(this, e);
        }

        protected virtual void OnPlaybackStateChanged(PlaybackStateChangedEventArgs e)
        {
            PlaybackStateChanged?.Invoke(this, e);
        }

        protected virtual void OnUserActionRequired(UserActionRequiredEventArgs e)
        {
            UserActionRequired?.Invoke(this, e);
        }

        protected virtual void OnAmsStatusChanged(AmsStatusEventArgs e)
        {
            AmsStatusChanged?.Invoke(this, e);
        }

        #endregion

        #region Helper Methods and Data Models

        /// <summary>
        /// 获取已知服务的名称
        /// </summary>
        private string GetKnownServiceName(Guid uuid)
        {
            string fullUuid = uuid.ToString().ToUpperInvariant();

            var knownFullUuids = new Dictionary<string, string>
            {
                { "7905F431-B5CE-4E99-A40F-4B1E122D00D0", "Apple Notification Center Service (ANCS)" },
                { "89D3502B-0F36-433A-8EF4-C502AD55F8DC", "Apple Media Service (AMS)" },
                { "D0611E78-BBB4-4591-A5F8-487910AE4366", "Apple Service" },
                { "9FA480E0-4967-4542-9390-D343DC5D04AE", "Apple Service" },
            };

            if (knownFullUuids.ContainsKey(fullUuid))
            {
                return knownFullUuids[fullUuid];
            }

            // 提取16位短UUID进行匹配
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
                _ => string.Empty,
            };
        }

        #endregion
    }

    #region Data Models and Event Args

    /// <summary>
    /// 蓝牙服务信息
    /// </summary>
    public class BluetoothServiceInfo
    {
        public string DeviceName { get; set; } = string.Empty;
        public Guid ServiceUuid { get; set; }
        public string ServiceName { get; set; } = string.Empty;
        public string ServiceUuidString => ServiceUuid.ToString();
    }

    /// <summary>
    /// 服务发现完成事件的参数。
    /// </summary>
    public class ServiceDiscoveryCompletedEventArgs : EventArgs
    {
        public ObservableCollection<BluetoothServiceInfo> Services { get; set; } = new ObservableCollection<BluetoothServiceInfo>();
    }

    /// <summary>
    /// 发现新服务事件的参数。
    /// </summary>
    public class ServiceFoundEventArgs : EventArgs
    {
        public BluetoothServiceInfo ServiceInfo { get; set; } = new BluetoothServiceInfo();
    }

    /// <summary>
    /// 蓝牙服务错误事件的参数。
    /// </summary>
    public class BluetoothServiceErrorEventArgs : EventArgs
    {
        public string ErrorMessage { get; set; } = string.Empty;
    }

    /// <summary>
    /// 媒体播放器信息
    /// </summary>
    public class MediaPlayerInfo
    {
        public string Name { get; set; } = string.Empty;
        public PlaybackState PlaybackState { get; set; }
        public float Volume { get; set; }
        public DateTime LastUpdated { get; set; } = DateTime.Now;

        public override string ToString()
        {
            return $"{Name} - {PlaybackState} (音量: {Volume:P0})";
        }
    }

    /// <summary>
    /// 媒体队列信息
    /// </summary>
    public class MediaQueueInfo
    {
        public int CurrentIndex { get; set; }
        public int TotalCount { get; set; }
        public byte ShuffleMode { get; set; }
        public byte RepeatMode { get; set; }
        public DateTime LastUpdated { get; set; } = DateTime.Now;

        public override string ToString()
        {
            return $"曲目 {CurrentIndex + 1}/{TotalCount} (随机: {ShuffleMode}, 重复: {RepeatMode})";
        }
    }

    /// <summary>
    /// 媒体曲目信息
    /// </summary>
    public class MediaTrackInfo
    {
        public string Artist { get; set; } = string.Empty;
        public string Album { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public float Duration { get; set; }
        public DateTime LastUpdated { get; set; } = DateTime.Now;

        public override string ToString()
        {
            return $"{Artist} - {Title} ({Album}) - {TimeSpan.FromSeconds(Duration):mm\\:ss}";
        }
    }

    /// <summary>
    /// 媒体信息更新事件参数
    /// </summary>
    public class MediaInfoUpdatedEventArgs : EventArgs
    {
        public MediaPlayerInfo PlayerInfo { get; set; } = new MediaPlayerInfo();
        public MediaQueueInfo QueueInfo { get; set; } = new MediaQueueInfo();
        public MediaTrackInfo TrackInfo { get; set; } = new MediaTrackInfo();
    }

    /// <summary>
    /// 播放状态变化事件参数
    /// </summary>
    public class PlaybackStateChangedEventArgs : EventArgs
    {
        public PlaybackState OldState { get; set; }
        public PlaybackState NewState { get; set; }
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
    /// AMS 状态事件参数
    /// </summary>
    public class AmsStatusEventArgs : EventArgs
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