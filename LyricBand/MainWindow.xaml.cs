using LyricBand.Services;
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
        private int _currentLyricIndex = 0;
        private readonly List<string> _lyrics = new()
        {
            "As they melt the years away",
            "Oh, the simple things of life",
            "Are the only things that matter",
            "In this crazy, mixed-up world"
        };
        private DispatcherTimer _lyricTimer;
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


            // *** 修改 1: 将异步初始化和窗口移动操作推迟到窗口加载后 ***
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
            if (args.WindowActivationState == WindowActivationState.CodeActivated&& firstLoad) {
                firstLoad = false;
                // Initialize and start the lyric timer
                MoveToTaskbar();
                InitializeLyricTimer();
                await InitializeBluetoothServiceAsync();
            }
       
        }

        private async Task InitializeBluetoothServiceAsync()
        {
            // 初始化服务和UI集合
            _bluetoothService = new BluetoothService();
            // 订阅服务发现完成事件
            _bluetoothService.ServiceFound += OnServiceFound;

            // 订阅媒体通知事件
            _bluetoothService.MediaNotificationReceived += OnMediaNotificationReceived;
            _bluetoothService.MediaNotificationRemoved += OnMediaNotificationRemoved;
            _bluetoothService.ErrorOccurred += OnBluetoothError;
            await _bluetoothService.GetConnectedDeviceServicesAsync();
            await InitializeAncsAsync();
            DiscoveredServices = new ObservableCollection<BluetoothServiceInfo>();

        }


        private void OnServiceFound(object? sender, ServiceFoundEventArgs e)
        {
            Debug.WriteLine($"Service found: {e.ServiceInfo.DeviceName} - {e.ServiceInfo.ServiceName} ({e.ServiceInfo.ServiceUuid})");
            
            //// 每找到一个服务就立即添加到UI
            //this.DispatcherQueue.TryEnqueue(() =>
            //{
            //    DiscoveredServices.Add(e.ServiceInfo);
            //});
        }
        // 初始化 ANCS 监听
        public async Task InitializeAncsAsync()
        {
            bool success = await _bluetoothService.InitializeAncsForMediaNotificationsAsync();
            if (success)
            {
                // ANCS 初始化成功，开始接收媒体通知
                Debug.WriteLine("ANCS 初始化成功，开始监听媒体通知...");
            }
        }

        // 处理媒体通知
        private void OnMediaNotificationReceived(object sender, MediaNotificationEventArgs e)
        {
            var mediaInfo = e.MediaInfo;

            // 更新 UI 或处理媒体信息
            Debug.WriteLine($"收到媒体通知:");
            Debug.WriteLine($"  应用: {mediaInfo.AppIdentifier}");
            Debug.WriteLine($"  标题: {mediaInfo.Title}");
            Debug.WriteLine($"  副标题: {mediaInfo.Subtitle}");
            Debug.WriteLine($"  消息: {mediaInfo.Message}");
            Debug.WriteLine($"  时间: {mediaInfo.Timestamp}");

            // 这里可以更新你的歌词显示或其他媒体相关功能
        }

        // 处理媒体通知移除
        private void OnMediaNotificationRemoved(object sender, MediaNotificationRemovedEventArgs e)
        {
            Debug.WriteLine($"媒体通知已移除: {e.NotificationUid}");
            // 清理相关资源或更新 UI
        }

        // 处理错误
        private void OnBluetoothError(object sender, BluetoothServiceErrorEventArgs e)
        {
            Debug.WriteLine($"蓝牙服务错误: {e.ErrorMessage}");
        }

        // 清理资源
        public async Task CleanupAsync()
        {
            await _bluetoothService.CleanupAsync();
        }
        private void InitializeLyricTimer()
        {
            _lyricTimer = new DispatcherTimer();
            _lyricTimer.Interval = TimeSpan.FromSeconds(2); // 每2秒触发一次
            _lyricTimer.Tick += LyricTimer_Tick;
            // 只在窗口激活时启动定时器，避免重复启动
            if (!_lyricTimer.IsEnabled)
            {
                _lyricTimer.Start();
            }
        }


        private void LyricTimer_Tick(object sender, object e)
        {
            // 更新歌词索引
            _currentLyricIndex = (_currentLyricIndex + 1) % _lyrics.Count;

            // 更新LyricTextBlock的文本
            LyricTextBlock.Text = _lyrics[_currentLyricIndex];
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
            newWindowRect.left = (int)(reBarRect.X- Root.Width-40);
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

           // ClipWindow().ConfigureAwait(false);
        }
    }
}
