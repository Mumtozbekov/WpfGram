using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

using Telegram.Td.Api;

using WpfGram.Extensions;
using WpfGram.Helpers;
using WpfGram.Services.Telegram;
using WpfGram.TgHandlers;
using WpfGram.Utils;

using TdApi = Telegram.Td.Api;

namespace WpfGram.Controls
{
    /// <summary>
    /// Логика взаимодействия для AnimatedStickerView.xaml
    /// </summary>
    public partial class AnimatedStickerView : ContentControl
    {


        public bool AnimationClicked
        {
            get { return (bool)GetValue(AnimationClickedProperty); }
            set { SetValue(AnimationClickedProperty, value); OnAnimationClick(); }
        }

        // Using a DependencyProperty as the backing store for AnimationClicked.  This enables animation, styling, binding, etc...
        public static readonly DependencyProperty AnimationClickedProperty =
            DependencyProperty.Register("AnimationClicked", typeof(bool), typeof(AnimatedStickerView), new PropertyMetadata(false));

        private  void OnAnimationClick()
        {
            if (AnimationClicked is true)
                PremiumPlayer.PlayAnimation();
        }

        /// <summary>Width and height of the animation: 250 in messages, smaller in the sticker panel.</summary>
        public double AnimationSize
        {
            get => (double)GetValue(AnimationSizeProperty);
            set => SetValue(AnimationSizeProperty, value);
        }

        public static readonly DependencyProperty AnimationSizeProperty =
            DependencyProperty.Register(nameof(AnimationSize), typeof(double), typeof(AnimatedStickerView), new PropertyMetadata(250.0));

        /// <summary>The animation is loaded and playing (the sticker panel then hides the still picture under it).</summary>
        public event EventHandler? AnimationStarted;

        private string AnimatedStickerPath;
        private string PremiumAnimationPath;
        private Message? _message;
        public AnimatedStickerView()
        {
            InitializeComponent();
            // A Lottie view keeps its render timer running while it is out of the tree (a message scrolled
            // away, a panel cell left): stop it, and start again when shown again.
            Unloaded += (_, _) =>
            {
                Stop(AnimatedStickerPlayer);
                Stop(PremiumPlayer);
            };
            Loaded += (_, _) => StartIfReady();
        }

        private bool _startedRaised;

        // Plays once the file is known and the view is in the tree, whichever comes last (AutoPlay may
        // already have started it when the file name was set).
        private void StartIfReady()
        {
            if (string.IsNullOrEmpty(AnimatedStickerPlayer.FileName) || !IsLoaded)
                return;
            if (!AnimatedStickerPlayer.IsPlaying)
                AnimatedStickerPlayer.PlayAnimation();
            if (!_startedRaised)
            {
                _startedRaised = true;
                AnimationStarted?.Invoke(this, EventArgs.Empty);
            }
        }

        // StopAnimation throws NullReferenceException on a view that never loaded an animation.
        private static void Stop(LottieSharp.WPF.LottieAnimationView player)
        {
            if (player.IsPlaying)
                player.StopAnimation();
        }

        public override void OnApplyTemplate()
        {
            base.OnApplyTemplate();
            // A message (chat) or a bare sticker (sticker panel: no premium animation, no clicks).
            _message = DataContext as Message;
            var content = _message?.Content;
            Sticker? sticker = DataContext as Sticker;
            if (content is MessageSticker st)
            {
                sticker = st.Sticker;
                if (st.IsPremium)
                    GetPremiumAnimation(sticker.FullType).Forget();
            }
            else if (content is MessageAnimatedEmoji anim)
                sticker = anim.AnimatedEmoji.Sticker;

            GetAnimationPath(sticker).Forget();

        }



        private async Task GetAnimationPath(Sticker? sticker)
        {
            if (sticker != null)
            {

                if (!string.IsNullOrEmpty(sticker.StickerValue.Local.Path) && System.IO.File.Exists(sticker.StickerValue.Local.Path.Replace(".tgs", "")))
                {
                    AnimatedStickerPath = sticker.StickerValue.Local.Path.Replace(".tgs", "");


                }
                else
                {
                    AnimatedStickerPath = await Task.Run(async () =>
                    {

                        try
                        {
                            var stickerPath = await App.GetRequiredService<FileStore>().DownloadAsync(sticker.StickerValue.Id);
                            if (string.IsNullOrEmpty(stickerPath))
                                return string.Empty;
                            stickerPath = ZipUtils.ExtractEntry(stickerPath, sticker.Id.ToString());
                            return stickerPath;
                        }
                        catch (Exception ex)
                        {
                            Debug.WriteLine($"[AnimatedStickerView] Sticker download failed: {ex}");
                            return string.Empty;
                        }
                    });
                }
                AnimatedStickerPlayer.FileName = AnimatedStickerPath;
                StartIfReady();
            }
        }
        private async Task GetPremiumAnimation(StickerFullType fullType)
        {

            if (fullType is StickerFullTypeRegular regular && regular.PremiumAnimation is File file)
            {

                if (!string.IsNullOrEmpty(file.Local.Path) && System.IO.File.Exists(file.Local.Path.Replace(".tgs", "")))
                {
                    PremiumAnimationPath = file.Local.Path.Replace(".tgs", "");


                }
                else
                {
                    PremiumAnimationPath = await Task.Run(async () =>
                    {

                        try
                        {
                            var stickerPath = await App.GetRequiredService<FileStore>().DownloadAsync(file.Id);
                            if (string.IsNullOrEmpty(stickerPath))
                                return string.Empty;
                            stickerPath = ZipUtils.ExtractEntry(stickerPath, file.Id.ToString());
                            return stickerPath;
                        }
                        catch (Exception ex)
                        {
                            Debug.WriteLine($"[AnimatedStickerView] Premium animation download failed: {ex}");
                            return string.Empty;
                        }
                    });
                }
                PremiumPlayer.FileName = PremiumAnimationPath;

            }

        }
        private void AnimatedStickerPlayer_MouseDown(object sender, MouseButtonEventArgs e)
        {
            if (!string.IsNullOrEmpty(PremiumAnimationPath) && _message != null)
            {
                PremiumPlayer.Visibility = Visibility.Visible;
                PremiumPlayer?.PlayAnimation();
                TgClientHelper.TgClient.Send(new ClickAnimatedEmojiMessage(_message.ChatId, _message.Id),new DefaultHandler());
            }
        }

        private void PremiumPlayer_OnStop(object sender, EventArgs e)
        {
            PremiumPlayer.Visibility= Visibility.Collapsed;

        }
    }
}
