using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using System;
using System.Globalization;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Graphics.Display;

namespace LyricBand
{
    public sealed class AnimatedTextBlock : Control
    {
        private TextBlock? _oldTextBlock;
        private TextBlock? _newTextBlock;
        private TranslateTransform? _oldTextTransform;
        private TranslateTransform? _newTextTransform;
        private Storyboard? _fadeOutUpStoryboard;
        private Storyboard? _fadeInDownStoryboard;
        private Storyboard? _oldScrollStoryboard;
        private Storyboard? _newScrollStoryboard;
        private Grid? _rootGrid;

        public AnimatedTextBlock()
        {
            this.DefaultStyleKey = typeof(AnimatedTextBlock);
            this.SizeChanged += OnSizeChanged;
        }

        private void OnSizeChanged(object sender, SizeChangedEventArgs e)
        {
            UpdateScrollAnimation();
        }

        public static readonly DependencyProperty TextWrappingProperty =
            DependencyProperty.Register(
                nameof(TextWrapping),
                typeof(TextWrapping),
                typeof(AnimatedTextBlock),
                new PropertyMetadata(TextWrapping.NoWrap));

        public TextWrapping TextWrapping
        {
            get => (TextWrapping)GetValue(TextWrappingProperty);
            set => SetValue(TextWrappingProperty, value);
        }

        // 新增：是否启用滚动
        public static readonly DependencyProperty EnableScrollingProperty =
            DependencyProperty.Register(
                nameof(EnableScrolling),
                typeof(bool),
                typeof(AnimatedTextBlock),
                new PropertyMetadata(true, OnEnableScrollingChanged));

        public bool EnableScrolling
        {
            get => (bool)GetValue(EnableScrollingProperty);
            set => SetValue(EnableScrollingProperty, value);
        }

        // 新增：滚动速度
        public static readonly DependencyProperty ScrollDurationProperty =
            DependencyProperty.Register(
                nameof(ScrollDuration),
                typeof(TimeSpan),
                typeof(AnimatedTextBlock),
                new PropertyMetadata(TimeSpan.FromSeconds(10)));

        public TimeSpan ScrollDuration
        {
            get => (TimeSpan)GetValue(ScrollDurationProperty);
            set => SetValue(ScrollDurationProperty, value);
        }

        private static void OnEnableScrollingChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is AnimatedTextBlock control)
            {
                control.UpdateScrollAnimation();
            }
        }

        protected override void OnApplyTemplate()
        {
            base.OnApplyTemplate();

            _oldTextBlock = GetTemplateChild("OldTextBlock") as TextBlock;
            _newTextBlock = GetTemplateChild("NewTextBlock") as TextBlock;
            _oldTextTransform = GetTemplateChild("OldTextTransform") as TranslateTransform;
            _newTextTransform = GetTemplateChild("NewTextTransform") as TranslateTransform;
            _rootGrid = GetTemplateChild("RootGrid") as Grid;

            if (_rootGrid is not null)
            {
                if (_rootGrid.Resources.ContainsKey("FadeOutUpStoryboard"))
                {
                    _fadeOutUpStoryboard = _rootGrid.Resources["FadeOutUpStoryboard"] as Storyboard;
                }
                if (_rootGrid.Resources.ContainsKey("FadeInDownStoryboard"))
                {
                    _fadeInDownStoryboard = _rootGrid.Resources["FadeInDownStoryboard"] as Storyboard;
                }
                if (_rootGrid.Resources.ContainsKey("OldTextScrollStoryboard"))
                {
                    _oldScrollStoryboard = _rootGrid.Resources["OldTextScrollStoryboard"] as Storyboard;
                }
                if (_rootGrid.Resources.ContainsKey("NewTextScrollStoryboard"))
                {
                    _newScrollStoryboard = _rootGrid.Resources["NewTextScrollStoryboard"] as Storyboard;
                }
            }

            if (_oldTextBlock is not null && _newTextBlock is not null)
            {
                _oldTextBlock.Text = Text;
                _newTextBlock.Text = Text;
                _oldTextBlock.SizeChanged += OnTextBlockSizeChanged;
                _newTextBlock.SizeChanged += OnTextBlockSizeChanged;
            }

            UpdateScrollAnimation();
        }

        private void OnTextBlockSizeChanged(object sender, SizeChangedEventArgs e)
        {
            UpdateScrollAnimation();
        }

        private void UpdateScrollAnimation()
        {
            if (_oldScrollStoryboard == null || _newScrollStoryboard == null ||
                _oldTextBlock == null || _newTextBlock == null)
                return;

            //// 停止当前的滚动动画
            //_oldScrollStoryboard.Stop();
            _newScrollStoryboard.Stop();

            if (!EnableScrolling || ActualWidth == 0)
                return;

            // 检查文本是否超出控件宽度
            var textWidth = GetTextWidth(Text);
            if (textWidth > ActualWidth)
            {
                // 设置滚动动画参数
                var scrollDistance = textWidth - ActualWidth + 20;

                // 更新两个滚动动画的参数
               // UpdateScrollStoryboard(_oldScrollStoryboard, scrollDistance);
                UpdateScrollStoryboard(_newScrollStoryboard, scrollDistance);

                // 启动动画
               // _oldScrollStoryboard.Begin();
                _newScrollStoryboard.Begin();
            }
            else
            {
                // 文本没有超出，重置位置
                ResetTextPosition();
            }
        }

        private void UpdateScrollStoryboard(Storyboard storyboard, double scrollDistance)
        {
            if (storyboard?.Children.Count > 0)
            {
                var animation = storyboard.Children[0] as DoubleAnimation;
                if (animation != null)
                {
                    animation.To = -scrollDistance;
                    animation.Duration = new Duration(ScrollDuration);
                }
            }
        }

        // 这个方法现在非常纯粹，只做一件事：测量文本宽度
        // 它必须在 UI 线程上被调用
        private double GetTextWidth(string text)
        {
            if (string.IsNullOrEmpty(text) || _oldTextBlock == null)
                return 0;

            var textBlock = new TextBlock
            {
                Text = text+"MMM",
                FontSize = _oldTextBlock.FontSize,
                FontFamily = _oldTextBlock.FontFamily,
                FontWeight = _oldTextBlock.FontWeight,
                FontStyle = _oldTextBlock.FontStyle,
                TextTrimming = _oldTextBlock.TextTrimming,
                TextAlignment = _oldTextBlock.TextAlignment,
                TextWrapping = TextWrapping.NoWrap // 确保不换行
            };

            // Measure 方法会自动处理 DPI 缩放
            textBlock.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
            return textBlock.DesiredSize.Width*1.25;
        }

        private void ResetTextPosition()
        {
            if (_oldTextTransform != null)
            {
                _oldTextTransform.X = 0;
            }
            if (_newTextTransform != null)
            {
                _newTextTransform.X = 0;
            }
        }

        public static readonly DependencyProperty TextProperty =
            DependencyProperty.Register(
                nameof(Text),
                typeof(string),
                typeof(AnimatedTextBlock),
                new PropertyMetadata(null, OnTextChanged));

        public string Text
        {
            get => (string)GetValue(TextProperty);
            set => SetValue(TextProperty, value);
        }

        private static void OnTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is AnimatedTextBlock control)
            {
                control.StartAnimation((string)e.NewValue);
            }
        }

        private void StartAnimation(string newText)
        {
            if (_oldTextBlock == null || _newTextBlock == null || _fadeOutUpStoryboard == null || _fadeInDownStoryboard == null)
            {
                return;
            }

            if (_oldTextBlock.Text == newText)
            {
                return;
            }

            // 停止当前的滚动动画
            _oldScrollStoryboard?.Stop();
            _newScrollStoryboard?.Stop();

            _newTextBlock.Text = newText;

            _newTextBlock.Opacity = 0;
            if (_newTextTransform != null)
            {
                _newTextTransform.Y = 20;
            }

            _fadeInDownStoryboard.Begin();
            _fadeOutUpStoryboard.Begin();

            EventHandler<object>? completedHandler = null;
            completedHandler = (s, e) =>
            {
                if (_fadeOutUpStoryboard is not null && completedHandler is not null)
                {
                    _fadeOutUpStoryboard.Completed -= completedHandler;
                }
                // 动画完成后更新滚动
                UpdateScrollAnimation();
            };

            if (_fadeOutUpStoryboard is not null && completedHandler is not null)
            {
                _fadeOutUpStoryboard.Completed += completedHandler;
            }
        }
    }
}