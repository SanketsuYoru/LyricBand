using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace LyricBand // 确保命名空间与你的项目一致
{
    public sealed class AnimatedTextBlock : Control
    {
        private TextBlock? _oldTextBlock;
        private TextBlock? _newTextBlock;
        private Storyboard? _fadeOutUpStoryboard;
        private Storyboard? _fadeInDownStoryboard;

        public AnimatedTextBlock()
        {
            this.DefaultStyleKey = typeof(AnimatedTextBlock);
        }

        public static readonly DependencyProperty TextWrappingProperty =
                  DependencyProperty.Register(
                      nameof(TextWrapping),
                      typeof(TextWrapping),
                      typeof(AnimatedTextBlock),
                      new PropertyMetadata(TextWrapping.NoWrap)); // <-- 只需一个默认值

        public TextWrapping TextWrapping
        {
            get => (TextWrapping)GetValue(TextWrappingProperty);
            set => SetValue(TextWrappingProperty, value);
        }


        // 重写 OnApplyTemplate，在模板应用后获取控件引用
        protected override void OnApplyTemplate()
        {
            base.OnApplyTemplate();

            // 从模板中获取我们命名的控件
            _oldTextBlock = GetTemplateChild("OldTextBlock") as TextBlock;
            _newTextBlock = GetTemplateChild("NewTextBlock") as TextBlock;

            // 从模板根 Grid 的 Resources 中获取 Storyboard（在 Generic.xaml 中使用 x:Key 定义）
            var rootGrid = GetTemplateChild("RootGrid") as Grid;
            if (rootGrid is not null)
            {
                // Try to retrieve storyboards from resources by key
                if (rootGrid.Resources.ContainsKey("FadeOutUpStoryboard"))
                {
                    _fadeOutUpStoryboard = rootGrid.Resources["FadeOutUpStoryboard"] as Storyboard;
                }
                if (rootGrid.Resources.ContainsKey("FadeInDownStoryboard"))
                {
                    _fadeInDownStoryboard = rootGrid.Resources["FadeInDownStoryboard"] as Storyboard;
                }
            }

            // 初始化时，确保两个 TextBlock 都显示初始文本
            if (_oldTextBlock is not null && _newTextBlock is not null)
            {
                _oldTextBlock.Text = Text;
                _newTextBlock.Text = Text;
            }
        }

        // 依赖属性：Text
        // 这是我们可以绑定和设置动画的属性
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

        // 当 Text 属性改变时调用此方法
        private static void OnTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is AnimatedTextBlock control)
            {
                control.StartAnimation((string)e.NewValue);
            }
        }

        private void StartAnimation(string newText)
        {
            // 如果控件还未加载完成，则不执行动画
            if (_oldTextBlock == null || _newTextBlock == null || _fadeOutUpStoryboard == null || _fadeInDownStoryboard == null)
            {
                return;
            }

            // 如果新旧文本相同，则无需动画
            if (_oldTextBlock.Text == newText)
            {
                return;
            }

            // 1. 设置新文本块的内容
            _newTextBlock.Text = newText;

            // 2. 重置新文本块的状态（透明，在下方）
            _newTextBlock.Opacity = 0;
            // 确保 _newTextBlock.RenderTransform 是 TranslateTransform 类型，否则新建一个
            if (!(_newTextBlock.RenderTransform is TranslateTransform translateTransform))
            {
                translateTransform = new TranslateTransform();
                _newTextBlock.RenderTransform = translateTransform;
            }
            translateTransform.Y = 20;

            // 3. 开始淡入动画
            _fadeInDownStoryboard.Begin();

            // 4. 开始淡出动画
            _fadeOutUpStoryboard.Begin();

            // 5. 动画完成后，交换角色。使用一次性订阅以避免重复订阅造成的泄漏
            EventHandler<object>? completedHandler = null;
            completedHandler = (s, e) =>
            {
                if (_fadeOutUpStoryboard is not null && completedHandler is not null)
                {
                    _fadeOutUpStoryboard.Completed -= completedHandler;
                }
            };

            if (_fadeOutUpStoryboard is not null && completedHandler is not null)
            {
                _fadeOutUpStoryboard.Completed += completedHandler;
            }
        }
    }
}
