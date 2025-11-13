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
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Foundation.Collections;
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
        private readonly AppWindow _appWindow;
        private int _currentLyricIndex = 0;
        private readonly List<string> _lyrics = new()
        {
            "As they melt the years away",
            "Oh, the simple things of life",
            "Are the only things that matter",
            "In this crazy, mixed-up world"
        };
        private DispatcherTimer _lyricTimer;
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
            // Initialize and start the lyric timer
            MoveToTaskbar();
            InitializeLyricTimer();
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
