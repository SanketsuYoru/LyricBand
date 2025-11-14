using LyricBand.Services;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Windows.Devices.Bluetooth;
using Windows.Foundation;
using Windows.Foundation.Collections;
using Windows.UI.WindowManagement;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.WindowsAndMessaging;
using static LyricBand.Services.BluetoothService;

// To learn more about WinUI, the WinUI project structure,
// and more about our project templates, see: http://aka.ms/winui-project-info.

namespace LyricBand
{
    /// <summary>
    /// An empty window that can be used on its own or navigated to within a Frame.
    /// </summary>
    public sealed partial class MainWindow : Window
    {
        private readonly uint WM_TASKBAR_RESTART;
        private readonly HWND _hwnd;
        private readonly Microsoft.UI.Windowing.AppWindow _appWindow;
        private BluetoothService _bluetoothService;
        private bool firstLoad = true;

        public ObservableCollection<BluetoothServiceInfo> DiscoveredServices { get; private set; }

        public MainWindow()
        {
            InitializeComponent();
            _appWindow = this.AppWindow;

            // Define the TaskbarCreated message for handling taskbar recreation
            WM_TASKBAR_RESTART = PInvoke.RegisterWindowMessage("TaskbarCreated");

            // Get the window handle (HWND) for the current window
            _hwnd = new HWND(WinRT.Interop.WindowNative.GetWindowHandle(this).ToInt32());

            // Move the window to the taskbar
            ExtendsContentIntoTitleBar = true;
            _appWindow.TitleBar?.PreferredHeightOption = TitleBarHeightOption.Collapsed;

            // 订阅窗口事件以在正确的时机执行操作
            this.Activated += MainWindow_Activated;
            this.Closed += MainWindow_Closed;
        }

        private async void MainWindow_Closed(object sender, WindowEventArgs args)
        {
            if (_bluetoothService != null)
            {
                await CleanupAsync();
            }
        }

        private async void MainWindow_Activated(object sender, WindowActivatedEventArgs args)
        {
            if (args.WindowActivationState == WindowActivationState.CodeActivated && firstLoad)
            {
                firstLoad = false;
                // Initialize and start the lyric timer
                MoveToTaskbar();
                await InitializeBluetoothServiceAsync();
            }
        }

        private async Task InitializeBluetoothServiceAsync()
        {
            // 初始化服务和UI集合
            _bluetoothService = new BluetoothService();

            // 订阅服务发现完成事件
            _bluetoothService.ServiceFound += OnServiceFound;
            _bluetoothService.ServiceDiscoveryCompleted += OnServiceDiscoveryCompleted;

            // 订阅 AMS 媒体信息事件
            _bluetoothService.MediaInfoUpdated += OnMediaInfoUpdated;
            _bluetoothService.PlaybackStateChanged += OnPlaybackStateChanged;
            _bluetoothService.AmsStatusChanged += OnAmsStatusChanged;
            _bluetoothService.ErrorOccurred += OnBluetoothError;
            _bluetoothService.UserActionRequired += OnUserActionRequired;

            DiscoveredServices = new ObservableCollection<BluetoothServiceInfo>();

            // 开始发现服务
            await _bluetoothService.GetConnectedDeviceServicesAsync();
        }

        private void OnServiceFound(object? sender, ServiceFoundEventArgs e)
        {
            Debug.WriteLine($"Service found: {e.ServiceInfo.DeviceName} - {e.ServiceInfo.ServiceName} ({e.ServiceInfo.ServiceUuid})");

            // 每找到一个服务就立即添加到UI
            this.DispatcherQueue.TryEnqueue(() =>
            {
                DiscoveredServices.Add(e.ServiceInfo);
            });
        }

        private void OnServiceDiscoveryCompleted(object? sender, ServiceDiscoveryCompletedEventArgs e)
        {
            Debug.WriteLine($"Service discovery completed. Found {e.Services.Count} services.");

            // 服务发现完成后，尝试初始化 AMS
            _ = InitializeAmsAsync();
        }

        // 初始化 AMS 监听
        public async Task InitializeAmsAsync()
        {
            bool success = await _bluetoothService.InitializeAmsForMediaControlAsync();
            if (success)
            {
                // AMS 初始化成功，开始接收媒体信息
                Debug.WriteLine("AMS 初始化成功，开始监听媒体信息...");

                // 更新 UI 显示连接状态
                this.DispatcherQueue.TryEnqueue(() =>
                {
                    LyricTextBlock.Text = "已连接到媒体服务";
                });
            }
            else
            {
                Debug.WriteLine("AMS 初始化失败");
                this.DispatcherQueue.TryEnqueue(() =>
                {
                    LyricTextBlock.Text = "媒体服务连接失败";
                });
            }
        }

        // 处理媒体信息更新
        private void OnMediaInfoUpdated(object sender, MediaInfoUpdatedEventArgs e)
        {
            var playerInfo = e.PlayerInfo;
            var queueInfo = e.QueueInfo;
            var trackInfo = e.TrackInfo;

            Debug.WriteLine($"媒体信息更新:");
            Debug.WriteLine($"  播放器: {playerInfo.Name} - {playerInfo.PlaybackState} (音量: {playerInfo.Volume:P0})");
            Debug.WriteLine($"  队列: 曲目 {queueInfo.CurrentIndex + 1}/{queueInfo.TotalCount}");
            Debug.WriteLine($"  曲目: {trackInfo.Artist} - {trackInfo.Title}");

            // 更新 UI 显示当前播放的歌曲信息
            this.DispatcherQueue.TryEnqueue(() =>
            {
                // 如果有歌曲信息，显示歌曲信息，否则显示默认歌词
                if (!string.IsNullOrEmpty(trackInfo.Title))
                {
                    LyricTextBlock.Text = $"{trackInfo.Title}";
                    //LyricTextBlock.Text = $"{trackInfo.Artist} - {trackInfo.Title}";
                }
                else if (!string.IsNullOrEmpty(playerInfo.Name))
                {
                    LyricTextBlock.Text = $"{playerInfo.Name} - {playerInfo.PlaybackState}";
                }
            });
        }

        // 处理播放状态变化
        private void OnPlaybackStateChanged(object sender, PlaybackStateChangedEventArgs e)
        {
            Debug.WriteLine($"播放状态变化: {e.OldState} -> {e.NewState}");

            this.DispatcherQueue.TryEnqueue(() =>
            {
                // 根据播放状态更新显示
                switch (e.NewState)
                {
                    case PlaybackState.Playing:
                        LyricTextBlock.Foreground = new SolidColorBrush(Colors.Green);
                        break;
                    case PlaybackState.Paused:
                        LyricTextBlock.Foreground = new SolidColorBrush(Colors.Orange);
                        break;
                    default:
                        LyricTextBlock.Foreground = new SolidColorBrush(Colors.White);
                        break;
                }
            });
        }

        // 处理 AMS 状态变化
        private void OnAmsStatusChanged(object sender, AmsStatusEventArgs e)
        {
            Debug.WriteLine($"AMS 状态: {e.Status} (成功: {e.IsSuccess})");

            // 可以在 UI 上显示状态信息，或者记录到日志
            if (!e.IsSuccess)
            {
                // 对于错误状态，可以更新 UI 提示用户
                this.DispatcherQueue.TryEnqueue(() =>
                {
                    // 可以在这里添加状态显示逻辑
                });
            }
        }

        // 处理用户操作要求
        private void OnUserActionRequired(object sender, UserActionRequiredEventArgs e)
        {
            Debug.WriteLine($"需要用户操作: {e.Message} (类型: {e.ActionType})");

            // 显示用户提示
            this.DispatcherQueue.TryEnqueue(async () =>
            {
                var dialog = new ContentDialog
                {
                    Title = "蓝牙连接提示",
                    Content = e.Message,
                    PrimaryButtonText = "确定",
                    XamlRoot = this.Content.XamlRoot
                };

                await dialog.ShowAsync();
            });
        }

        // 处理错误
        private void OnBluetoothError(object sender, BluetoothServiceErrorEventArgs e)
        {
            Debug.WriteLine($"蓝牙服务错误: {e.ErrorMessage}");

            this.DispatcherQueue.TryEnqueue(() =>
            {
                LyricTextBlock.Text = $"蓝牙错误: {e.ErrorMessage}";
            });
        }

        // 清理资源
        public async Task CleanupAsync()
        {
            if (_bluetoothService != null)
            {
                await _bluetoothService.CleanupAsync();
            }
        }

        private void MoveToTaskbar()
        {
            if (_appWindow is null)
            {
                Debug.WriteLine("unexpectedly, AppWindow was null");
                return;
            }

            HWND thisWindow = _hwnd;
            HWND taskbarWindow = PInvoke.FindWindow("Shell_TrayWnd", null);
            HWND reBarWindow = PInvoke.FindWindowEx(taskbarWindow, HWND.Null, "ReBarWindow32", null);

            WINDOW_STYLE oldStyle = (WINDOW_STYLE)PInvoke.GetWindowLong(thisWindow, WINDOW_LONG_PTR_INDEX.GWL_STYLE);
            WINDOW_STYLE oldStyleButNotPopup = oldStyle & (~WINDOW_STYLE.WS_POPUP);
            WINDOW_STYLE nowAddChild = oldStyleButNotPopup | WINDOW_STYLE.WS_CHILD;

            PInvoke.SetWindowLong(thisWindow, WINDOW_LONG_PTR_INDEX.GWL_STYLE, (int)nowAddChild);
            PInvoke.SetParent(thisWindow, taskbarWindow);

            RECT taskbarRect = new();
            PInvoke.GetWindowRect(taskbarWindow, out taskbarRect);
            Debug.WriteLine($"taskbarRect: ({taskbarRect.X}, {taskbarRect.Y}), {taskbarRect.Size}");

            RECT reBarRect = new();
            PInvoke.GetWindowRect(reBarWindow, out reBarRect);
            Debug.WriteLine($"reBarRect: ({reBarRect.X}, {reBarRect.Y}), {reBarRect.Size}");

            RECT newWindowRect = new();
            newWindowRect.left = (int)(reBarRect.X - Root.Width - 40);
            newWindowRect.top = (int)((taskbarRect.Height - Root.Height) / 2);
            newWindowRect.right = (int)(reBarRect.X - 40);
            newWindowRect.bottom = 0;
            Debug.WriteLine($"newWindowRect: ({newWindowRect.left}, {newWindowRect.top}), ({newWindowRect.right}, {newWindowRect.bottom})");

            PInvoke.SetWindowRgn(_hwnd, HRGN.Null, true);

            PInvoke.SetWindowPos(thisWindow,
                         HWND.Null,
                         newWindowRect.left,
                         newWindowRect.top,
                         newWindowRect.Width,
                         newWindowRect.Height,
                         SET_WINDOW_POS_FLAGS.SWP_FRAMECHANGED | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);
        }

        // 可选：添加媒体控制方法供UI调用
        private async void PlayButton_Click(object sender, RoutedEventArgs e)
        {
            if (_bluetoothService?.IsConnected == true)
            {
                await _bluetoothService.PlayAsync();
            }
        }

        private async void PauseButton_Click(object sender, RoutedEventArgs e)
        {
            if (_bluetoothService?.IsConnected == true)
            {
                await _bluetoothService.PauseAsync();
            }
        }

        private async void NextButton_Click(object sender, RoutedEventArgs e)
        {
            if (_bluetoothService?.IsConnected == true)
            {
                await _bluetoothService.NextTrackAsync();
            }
        }

        private async void PreviousButton_Click(object sender, RoutedEventArgs e)
        {
            if (_bluetoothService?.IsConnected == true)
            {
                await _bluetoothService.PreviousTrackAsync();
            }
        }
    }
}