using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Microsoft.Win32;
using PriexoVideoCropper.Core;

namespace PriexoVideoCropper.App
{
    public sealed class MainWindow : Window
    {
        private FfmpegPaths _ffmpeg;
        private EncoderCapabilities _caps;
        private VideoInfo _video;
        private CropBox _detectedActiveBox;
        private CropBox _cropBox;
        private bool _isUpdatingUi;
        private bool _isBusy;
        private CancellationTokenSource _jobCts;
        private CancellationTokenSource _previewCts;
        private System.Windows.Threading.DispatcherTimer _scrubTimer;
        private string _lastOutputPath;
        private int _activeTabIndex;

        private readonly string _tempPreviewDir = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(), "PriexoVideoCropper", "previews");

        // Header & file controls
        private TextBlock _lblEngineBadge;
        private TextBox _tbSourcePath;
        private TextBlock _lblVideoInfo;
        private Button _btnBrowse;
        private Button _btnSettings;

        private enum CropDragMode
        {
            None,
            MoveBox,
            TopEdge,
            BottomEdge,
            LeftEdge,
            RightEdge,
            NewRect
        }

        private CropDragMode _dragMode = CropDragMode.None;
        private Point _dragStartCanvas;
        private CropBox _dragStartCrop;
        private bool _dragMoved;

        // Tabs
        private Button _tabBtnCrop;
        private Button _tabBtnCompress;
        private Button _tabBtnTrim;
        private Button _tabBtnJoin;
        private FrameworkElement _panelCrop;
        private FrameworkElement _panelCompress;
        private FrameworkElement _panelTrim;
        private FrameworkElement _panelJoin;

        // Preview controls
        private Grid _previewHost;
        private Image _imgPreview;
        private Canvas _cropOverlayCanvas;
        private TextBlock _lblPreviewOverlay;
        private Slider _scrubSlider;
        private TextBlock _lblScrubTime;
        private CheckBox _chkPreviewCropped;
        private double _currentPreviewSeconds;

        // Crop controls
        private RadioButton _rbCropAuto16x9;
        private RadioButton _rbCropManual;
        private TextBlock _lblDetectSummary;
        private Button _btnRedetect;
        private TextBox _tbTopBar;
        private TextBox _tbBottomBar;
        private TextBox _tbLeftBar;
        private TextBox _tbRightBar;
        private Slider _slTopBar;
        private Slider _slBottomBar;
        private CheckBox _chkCropInlineTrim;
        private TextBox _tbCropTrimStart;
        private TextBox _tbCropTrimEnd;
        private ComboBox _cbCropMode;
        private TextBlock _lblCropModeHint;
        private ComboBox _cbCropResolution;
        private ComboBox _cbCropEncoder;
        private CheckBox _chkCropVerifyQuality;
        private CheckBox _chkCropFillPlayback;
        private TextBox _tbCropOutput;
        private CheckBox _chkCropOverwrite;
        private Button _btnRunCrop;

        // Compress controls
        private TextBlock _lblCompressSourceSummary;
        private TextBlock _lblCompressModeHint;
        private ComboBox _cbCompressPreset;
        private ComboBox _cbCompressResolution;
        private TextBox _tbTargetMbps;
        private TextBox _tbMaxMbps;
        private TextBox _tbBufferMbps;
        private ComboBox _cbCompressEncoder;
        private CheckBox _chkMultipass;
        private CheckBox _chkSpatialAq;
        private CheckBox _chkVerifySsim;
        private TextBox _tbCompressOutput;
        private CheckBox _chkCompressOverwrite;
        private TextBlock _lblCompressResultInfo;
        private Button _btnRunCompress;

        // Trim controls
        private TextBox _tbTrimStart;
        private TextBox _tbTrimEnd;
        private TextBlock _lblTrimDuration;
        private RadioButton _rbTrimStreamCopy;
        private RadioButton _rbTrimExactLossless;
        private RadioButton _rbTrimExactCompact;
        private ComboBox _cbTrimResolution;
        private ComboBox _cbTrimEncoder;
        private TextBox _tbTrimOutput;
        private CheckBox _chkTrimOverwrite;
        private Button _btnRunTrim;

        // Join controls
        private sealed class JoinClipItem
        {
            public int Index { get; set; }
            public VideoInfo Info { get; set; }
            public string DisplayText
            {
                get
                {
                    if (Info == null) return "";
                    string audioTag = Info.HasAudio
                        ? string.Format(CultureInfo.InvariantCulture, "{0} {1}ch {2}Hz",
                            string.IsNullOrEmpty(Info.AudioCodec) ? "audio" : Info.AudioCodec,
                            Info.AudioChannels,
                            Info.AudioSampleRate)
                        : "No audio";
                    return string.Format(CultureInfo.InvariantCulture,
                        "{0}.  {1}\n     {2}×{3}  •  {4:0.##} fps  •  {5}  •  {6}  •  {7}  •  {8}",
                        Index,
                        Info.FileName,
                        Info.Width,
                        Info.Height,
                        Info.Fps,
                        VideoInfo.FormatTimestamp(Info.DurationSeconds),
                        string.IsNullOrEmpty(Info.VideoCodec) ? "?" : Info.VideoCodec,
                        VideoInfo.FormatBytes(Info.FileSizeBytes),
                        audioTag);
                }
            }
        }

        private readonly List<VideoInfo> _joinClips = new List<VideoInfo>();
        private readonly ObservableCollection<JoinClipItem> _joinDisplayItems = new ObservableCollection<JoinClipItem>();
        private ListBox _lbJoinClips;
        private TextBlock _lblJoinSummary;
        private Border _joinCompatBanner;
        private TextBlock _lblJoinCompat;
        private RadioButton _rbJoinStreamCopy;
        private RadioButton _rbJoinTrueLossless;
        private ComboBox _cbJoinResolution;
        private ComboBox _cbJoinEncoder;
        private TextBlock _lblJoinModeHint;
        private CheckBox _chkJoinVerify;
        private CheckBox _chkJoinOverwrite;
        private TextBox _tbJoinOutput;
        private Button _btnJoinAdd;
        private Button _btnJoinAddCurrent;
        private Button _btnJoinUp;
        private Button _btnJoinDown;
        private Button _btnJoinRemove;
        private Button _btnJoinClear;
        private Button _btnRunJoin;

        // Footer progress controls
        private ProgressBar _progressBar;
        private TextBlock _lblProgressStatus;
        private Button _btnCancel;
        private Button _btnOpenFolder;
        private Button _btnPlayOutput;

        public MainWindow(string initialVideoPath = null)
        {
            Title = "Priexo Video Cropper, Compressor, Trimmer and Joiner";
            Width = 1220;
            Height = 860;
            MinWidth = 1000;
            MinHeight = 700;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = Theme.BgBrush;
            Foreground = Theme.TextBrush;
            AllowDrop = true;

            DragEnter += OnWindowDragEnter;
            Drop += OnWindowDrop;
            Closing += (s, e) => { CleanupTempPreviews(); };

            _scrubTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(220)
            };
            _scrubTimer.Tick += async (s, e) =>
            {
                _scrubTimer.Stop();
                await RefreshPreviewAsync();
            };

            BuildUi();
            SwitchTab(0);
            UpdateCompressUiState();

            Loaded += async (s, e) =>
            {
                await InitializeEngineAsync();
                if (!string.IsNullOrWhiteSpace(initialVideoPath) && File.Exists(initialVideoPath))
                {
                    await LoadVideoAsync(initialVideoPath);
                }
            };
        }

        private void BuildUi()
        {
            var mainGrid = new Grid { Margin = new Thickness(16) };
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Header
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Source file bar
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // Body
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // Footer

            // 1. Header
            var headerGrid = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var titleStack = new StackPanel();
            titleStack.Children.Add(new TextBlock
            {
                Text = "Priexo Video Cropper, Compressor, Trimmer and Joiner",
                FontSize = 18.5,
                FontWeight = FontWeights.Bold,
                Foreground = Theme.TextBrush,
                FontFamily = new FontFamily("Segoe UI"),
                TextWrapping = TextWrapping.Wrap
            });
            titleStack.Children.Add(Theme.MakeMuted(
                "Lossless 8K & Multi-Res Cropper (No Black Bars)  •  Lossless & VBR Compressor  •  Lossless Trim  •  Exact-Resolution Joiner", 12));
            Grid.SetColumn(titleStack, 0);
            headerGrid.Children.Add(titleStack);

            var rightHeader = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _lblEngineBadge = new TextBlock
            {
                Text = "Checking FFmpeg...",
                Foreground = Theme.CyanBrush,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            var badgeBorder = new Border
            {
                Background = Theme.SurfaceBrush,
                BorderBrush = Theme.BorderBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(12, 5, 12, 5),
                Margin = new Thickness(0, 0, 10, 0),
                Child = _lblEngineBadge
            };
            _btnSettings = Theme.MakeButton("FFmpeg Settings");
            _btnSettings.Click += (s, e) =>
            {
                Dialogs.ShowSettingsDialog(this, _ffmpeg, async () => { await InitializeEngineAsync(); });
            };
            rightHeader.Children.Add(badgeBorder);
            rightHeader.Children.Add(_btnSettings);
            Grid.SetColumn(rightHeader, 1);
            headerGrid.Children.Add(rightHeader);

            Grid.SetRow(headerGrid, 0);
            mainGrid.Children.Add(headerGrid);

            // 2. Source File Card
            var sourceStack = new StackPanel();
            var fileRow = new Grid();
            fileRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            fileRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            fileRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var lblSrc = Theme.MakeTitle("Video File:", 13);
            lblSrc.VerticalAlignment = VerticalAlignment.Center;
            lblSrc.Margin = new Thickness(0, 0, 10, 0);
            Grid.SetColumn(lblSrc, 0);
            fileRow.Children.Add(lblSrc);

            _tbSourcePath = Theme.MakeTextBox("", readOnly: false);
            _tbSourcePath.ToolTip = "Drag and drop a video file anywhere onto the window, paste a path and press Enter, or click Browse Video.";
            _tbSourcePath.KeyDown += async (s, e) =>
            {
                if (e.Key == Key.Enter && !_isBusy)
                {
                    e.Handled = true;
                    await LoadVideoAsync(_tbSourcePath.Text);
                }
            };
            Grid.SetColumn(_tbSourcePath, 1);
            fileRow.Children.Add(_tbSourcePath);

            _btnBrowse = Theme.MakeButton("Browse Video...", primary: true);
            _btnBrowse.Margin = new Thickness(10, 0, 0, 0);
            _btnBrowse.Click += async (s, e) => await BrowseVideoAsync();
            Grid.SetColumn(_btnBrowse, 2);
            fileRow.Children.Add(_btnBrowse);

            sourceStack.Children.Add(fileRow);

            _lblVideoInfo = Theme.MakeMuted("Drop any video (.mkv, .mp4, .mov, .avi, .webm) here or click Browse Video.", 12);
            _lblVideoInfo.Margin = new Thickness(0, 7, 0, 0);
            sourceStack.Children.Add(_lblVideoInfo);

            var sourceCard = Theme.MakeCard(sourceStack, new Thickness(12), new Thickness(0, 0, 0, 12));
            Grid.SetRow(sourceCard, 1);
            mainGrid.Children.Add(sourceCard);

            // 3. Body: Left Preview + Right Tab Workspace
            var bodyGrid = new Grid();
            bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.12, GridUnitType.Star) });
            bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });

            var previewCard = BuildPreviewCard();
            Grid.SetColumn(previewCard, 0);
            bodyGrid.Children.Add(previewCard);

            var rightGrid = new Grid();
            rightGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            rightGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var tabBar = new System.Windows.Controls.Primitives.UniformGrid { Columns = 4, Margin = new Thickness(0, 0, 0, 10) };
            _tabBtnCrop = Theme.MakeButton("1. Crop");
            _tabBtnCrop.Padding = new Thickness(6, 7, 6, 7);
            _tabBtnCrop.Margin = new Thickness(0, 0, 4, 0);
            _tabBtnCrop.Click += (s, e) => SwitchTab(0);

            _tabBtnCompress = Theme.MakeButton("2. Compress");
            _tabBtnCompress.Padding = new Thickness(6, 7, 6, 7);
            _tabBtnCompress.Margin = new Thickness(2, 0, 2, 0);
            _tabBtnCompress.Click += (s, e) => SwitchTab(1);

            _tabBtnTrim = Theme.MakeButton("3. Trim");
            _tabBtnTrim.Padding = new Thickness(6, 7, 6, 7);
            _tabBtnTrim.Margin = new Thickness(2, 0, 2, 0);
            _tabBtnTrim.Click += (s, e) => SwitchTab(2);

            _tabBtnJoin = Theme.MakeButton("4. Join (Lossless)");
            _tabBtnJoin.Padding = new Thickness(6, 7, 6, 7);
            _tabBtnJoin.Margin = new Thickness(4, 0, 0, 0);
            _tabBtnJoin.Click += (s, e) => SwitchTab(3);

            tabBar.Children.Add(_tabBtnCrop);
            tabBar.Children.Add(_tabBtnCompress);
            tabBar.Children.Add(_tabBtnTrim);
            tabBar.Children.Add(_tabBtnJoin);
            Grid.SetRow(tabBar, 0);
            rightGrid.Children.Add(tabBar);

            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            var tabContentHost = new Grid();
            _panelCrop = BuildCropPanel();
            _panelCompress = BuildCompressPanel();
            _panelTrim = BuildTrimPanel();
            _panelJoin = BuildJoinPanel();
            tabContentHost.Children.Add(_panelCrop);
            tabContentHost.Children.Add(_panelCompress);
            tabContentHost.Children.Add(_panelTrim);
            tabContentHost.Children.Add(_panelJoin);
            scroll.Content = tabContentHost;

            Grid.SetRow(scroll, 1);
            rightGrid.Children.Add(scroll);

            Grid.SetColumn(rightGrid, 2);
            bodyGrid.Children.Add(rightGrid);

            Grid.SetRow(bodyGrid, 2);
            mainGrid.Children.Add(bodyGrid);

            // 4. Footer Progress Card
            var footerGrid = new Grid();
            footerGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            footerGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            _progressBar = new ProgressBar
            {
                Height = 10,
                Minimum = 0,
                Maximum = 100,
                Value = 0,
                Background = Theme.SurfaceBrush,
                Foreground = Theme.AccentBrush,
                BorderThickness = new Thickness(0),
                Margin = new Thickness(0, 0, 0, 8)
            };
            Grid.SetRow(_progressBar, 0);
            footerGrid.Children.Add(_progressBar);

            var statusRow = new Grid();
            statusRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            statusRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _lblProgressStatus = Theme.MakeMuted("Ready.", 12.5);
            _lblProgressStatus.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(_lblProgressStatus, 0);
            statusRow.Children.Add(_lblProgressStatus);

            var footerBtns = new StackPanel { Orientation = Orientation.Horizontal };
            _btnCancel = Theme.MakeButton("Cancel", danger: true);
            _btnCancel.IsEnabled = false;
            _btnCancel.Margin = new Thickness(8, 0, 0, 0);
            _btnCancel.Click += (s, e) => { if (_jobCts != null) _jobCts.Cancel(); };

            _btnOpenFolder = Theme.MakeButton("Open Output Folder");
            _btnOpenFolder.IsEnabled = false;
            _btnOpenFolder.Margin = new Thickness(8, 0, 0, 0);
            _btnOpenFolder.Click += (s, e) => OpenLastOutputFolder();

            _btnPlayOutput = Theme.MakeButton("Play Output");
            _btnPlayOutput.IsEnabled = false;
            _btnPlayOutput.Margin = new Thickness(8, 0, 0, 0);
            _btnPlayOutput.Click += (s, e) => PlayLastOutput();

            footerBtns.Children.Add(_btnCancel);
            footerBtns.Children.Add(_btnOpenFolder);
            footerBtns.Children.Add(_btnPlayOutput);
            Grid.SetColumn(footerBtns, 1);
            statusRow.Children.Add(footerBtns);

            Grid.SetRow(statusRow, 1);
            footerGrid.Children.Add(statusRow);

            var footerCard = Theme.MakeCard(footerGrid, new Thickness(12), new Thickness(0, 10, 0, 0));
            Grid.SetRow(footerCard, 3);
            mainGrid.Children.Add(footerCard);

            Content = mainGrid;
        }

        private Border BuildPreviewCard()
        {
            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var topRow = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var title = Theme.MakeTitle("Video Frame Preview", 14);
            title.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(title, 0);
            topRow.Children.Add(title);

            _chkPreviewCropped = Theme.MakeCheckBox("Preview Cropped Result");
            _chkPreviewCropped.Checked += async (s, e) => await RefreshPreviewAsync();
            _chkPreviewCropped.Unchecked += async (s, e) => await RefreshPreviewAsync();
            Grid.SetColumn(_chkPreviewCropped, 1);
            topRow.Children.Add(_chkPreviewCropped);

            Grid.SetRow(topRow, 0);
            grid.Children.Add(topRow);

            var previewBg = new Border
            {
                Background = Brushes.Black,
                BorderBrush = Theme.BorderBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                ClipToBounds = true,
                MinHeight = 280
            };

            _previewHost = new Grid();
            _imgPreview = new Image
            {
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            _imgPreview.SizeChanged += (s, e) => RedrawCropOverlay();
            _previewHost.SizeChanged += (s, e) => RedrawCropOverlay();
            _cropOverlayCanvas = new Canvas
            {
                Background = Brushes.Transparent,
                IsHitTestVisible = true
            };
            _cropOverlayCanvas.MouseLeftButtonDown += OnPreviewMouseDown;
            _cropOverlayCanvas.MouseMove += OnPreviewMouseMove;
            _cropOverlayCanvas.MouseLeftButtonUp += OnPreviewMouseUp;

            _lblPreviewOverlay = new TextBlock
            {
                Text = "Load a video to preview frames & black-bar crop lines",
                Foreground = Theme.MutedBrush,
                FontSize = 13,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            _previewHost.Children.Add(_imgPreview);
            _previewHost.Children.Add(_cropOverlayCanvas);
            _previewHost.Children.Add(_lblPreviewOverlay);
            previewBg.Child = _previewHost;
            Grid.SetRow(previewBg, 1);
            grid.Children.Add(previewBg);

            var scrubGrid = new Grid { Margin = new Thickness(0, 10, 0, 6) };
            scrubGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            scrubGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _scrubSlider = new Slider
            {
                Minimum = 0,
                Maximum = 100,
                Value = 0,
                IsEnabled = false,
                VerticalAlignment = VerticalAlignment.Center
            };
            _scrubSlider.ValueChanged += (s, e) =>
            {
                if (_isUpdatingUi || _video == null) return;
                _currentPreviewSeconds = _scrubSlider.Value;
                _lblScrubTime.Text = VideoInfo.FormatTimestamp(_currentPreviewSeconds);
                _scrubTimer.Stop();
                _scrubTimer.Start();
            };
            Grid.SetColumn(_scrubSlider, 0);
            scrubGrid.Children.Add(_scrubSlider);

            _lblScrubTime = new TextBlock
            {
                Text = "00:00.000",
                Foreground = Theme.CyanBrush,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12.5,
                Margin = new Thickness(10, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(_lblScrubTime, 1);
            scrubGrid.Children.Add(_lblScrubTime);

            Grid.SetRow(scrubGrid, 2);
            grid.Children.Add(scrubGrid);

            var jumpRow = new StackPanel { Orientation = Orientation.Horizontal };
            AddJumpButton(jumpRow, "5%", () => JumpFraction(0.05));
            AddJumpButton(jumpRow, "30s", () => JumpSeconds(30));
            AddJumpButton(jumpRow, "50s", () => JumpSeconds(50));
            AddJumpButton(jumpRow, "Middle", () => JumpFraction(0.50));
            AddJumpButton(jumpRow, "85%", () => JumpFraction(0.85));
            Grid.SetRow(jumpRow, 3);
            grid.Children.Add(jumpRow);

            return Theme.MakeCard(grid, new Thickness(12), new Thickness(0));
        }

        private void AddJumpButton(StackPanel parent, string label, Action onClick)
        {
            var b = Theme.MakeButton(label);
            b.Padding = new Thickness(10, 4, 10, 4);
            b.FontSize = 11.5;
            b.Margin = new Thickness(0, 0, 6, 0);
            b.Click += (s, e) => { if (_video != null) onClick(); };
            parent.Children.Add(b);
        }

        private FrameworkElement BuildCropPanel()
        {
            var stack = new StackPanel();

            var detStack = new StackPanel();
            var detHead = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            detHead.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            detHead.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var detTitle = Theme.MakeTitle("1. Crop Region (Auto-Detect or Manual Selection)", 14);
            detTitle.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(detTitle, 0);
            detHead.Children.Add(detTitle);

            _btnRedetect = Theme.MakeButton("Re-Detect Black Bars");
            _btnRedetect.Click += async (s, e) =>
            {
                if (_video == null) return;
                if (_rbCropManual != null && _rbCropManual.IsChecked == true)
                {
                    _isUpdatingUi = true;
                    _rbCropAuto16x9.IsChecked = true;
                    _isUpdatingUi = false;
                }
                await RunBlackBarDetectionAsync();
            };
            Grid.SetColumn(_btnRedetect, 1);
            detHead.Children.Add(_btnRedetect);
            detStack.Children.Add(detHead);

            _rbCropAuto16x9 = new RadioButton
            {
                Content = new TextBlock
                {
                    Text = "Auto-Detect (Selects active area without black bars — No side-crop)",
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = Theme.TextBrush,
                    FontSize = 12.2,
                    FontWeight = FontWeights.SemiBold
                },
                GroupName = "CropSelectionMode",
                IsChecked = true,
                VerticalContentAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 2, 0, 5)
            };
            _rbCropAuto16x9.Checked += async (s, e) =>
            {
                if (_isUpdatingUi) return;
                if (_video != null && !_isBusy)
                {
                    if (_detectedActiveBox != null)
                        ApplyDetectedBoxForCurrentMode();
                    else
                        await RunBlackBarDetectionAsync();
                }
            };

            _rbCropManual = new RadioButton
            {
                Content = new TextBlock
                {
                    Text = "Manual Selection (Free drag — auto-removes black bars inside selection)",
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = Theme.TextBrush,
                    FontSize = 12.2
                },
                GroupName = "CropSelectionMode",
                VerticalContentAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 8)
            };
            _rbCropManual.Checked += (s, e) =>
            {
                if (_isUpdatingUi) return;
                if (_video != null && _cropBox != null)
                {
                    _lblDetectSummary.Text = string.Format(
                        CultureInfo.InvariantCulture,
                        "Manual free-crop mode ({0}, {1}): drag any border freely, draw a box, or adjust Top/Bottom/Left/Right below.",
                        _cropBox.FfmpegFilter, _cropBox.AspectRatioLabel);
                    _lblDetectSummary.Foreground = Theme.CyanBrush;
                    UpdateResolutionAndBitrateUi();
                }
                RedrawCropOverlay();
            };
            detStack.Children.Add(_rbCropAuto16x9);
            detStack.Children.Add(_rbCropManual);

            _lblDetectSummary = Theme.MakeMuted("Load a video to automatically scan 11 points, or switch to Manual mode to drag crop handles on the preview.", 12);
            _lblDetectSummary.Margin = new Thickness(0, 0, 0, 10);
            detStack.Children.Add(_lblDetectSummary);

            var barGrid = new Grid();
            for (int i = 0; i < 4; i++) barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _tbTopBar = AddMarginEditor(barGrid, 0, "Top Bar (px)");
            _tbBottomBar = AddMarginEditor(barGrid, 1, "Bottom Bar (px)");
            _tbLeftBar = AddMarginEditor(barGrid, 2, "Left Bar (px)");
            _tbRightBar = AddMarginEditor(barGrid, 3, "Right Bar (px)");

            detStack.Children.Add(barGrid);
            detStack.Children.Add(BuildMarginSliderRow("Top Bar Slider:", out _slTopBar));
            detStack.Children.Add(BuildMarginSliderRow("Bottom Bar Slider:", out _slBottomBar));

            var btnFit16x9 = Theme.MakeButton("Fit Full-Screen (No Bars)", primary: false);
            btnFit16x9.Margin = new Thickness(0, 8, 8, 0);
            btnFit16x9.ToolTip = "Center-crop the active picture to full screen so playback fills the display edge-to-edge without black bars.";
            btnFit16x9.Click += async (s, e) => await ApplyFit16x9Async();

            var btnApplyMargins = Theme.MakeButton("Apply Margins");
            btnApplyMargins.Margin = new Thickness(0, 8, 8, 0);
            btnApplyMargins.Click += async (s, e) => await ApplyManualMarginsAsync();

            var btnResetCrop = Theme.MakeButton("Reset Full Frame");
            btnResetCrop.Margin = new Thickness(0, 8, 0, 0);
            btnResetCrop.Click += async (s, e) => await ResetCropMarginsAsync();

            var marginBtns = new WrapPanel();
            marginBtns.Children.Add(btnFit16x9);
            marginBtns.Children.Add(btnApplyMargins);
            marginBtns.Children.Add(btnResetCrop);

            detStack.Children.Add(marginBtns);
            stack.Children.Add(Theme.MakeCard(detStack));

            // Optional Inline Trim Card
            var trimCardStack = new StackPanel();
            _chkCropInlineTrim = Theme.MakeCheckBox("Also trim start/end during crop (single pass)", false);
            _chkCropInlineTrim.FontWeight = FontWeights.SemiBold;
            trimCardStack.Children.Add(_chkCropInlineTrim);

            var trimTimesGrid = new Grid { Margin = new Thickness(0, 8, 0, 0) };
            trimTimesGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            trimTimesGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            trimTimesGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var startStack = new StackPanel();
            startStack.Children.Add(Theme.MakeMuted("Start (HH:MM:SS.mmm)", 11.5));
            _tbCropTrimStart = Theme.MakeTextBox("00:00.000");
            startStack.Children.Add(_tbCropTrimStart);
            var btnUseIn = Theme.MakeButton("Use Scrubber");
            btnUseIn.FontSize = 11.5;
            btnUseIn.Padding = new Thickness(8, 3, 8, 3);
            btnUseIn.Margin = new Thickness(0, 4, 0, 0);
            btnUseIn.Click += (s, e) => { _tbCropTrimStart.Text = VideoInfo.FormatTimestamp(_currentPreviewSeconds); _chkCropInlineTrim.IsChecked = true; };
            startStack.Children.Add(btnUseIn);
            Grid.SetColumn(startStack, 0);
            trimTimesGrid.Children.Add(startStack);

            var endStack = new StackPanel();
            endStack.Children.Add(Theme.MakeMuted("End (HH:MM:SS.mmm)", 11.5));
            _tbCropTrimEnd = Theme.MakeTextBox("00:00.000");
            endStack.Children.Add(_tbCropTrimEnd);
            var btnUseOut = Theme.MakeButton("Use Scrubber");
            btnUseOut.FontSize = 11.5;
            btnUseOut.Padding = new Thickness(8, 3, 8, 3);
            btnUseOut.Margin = new Thickness(0, 4, 0, 0);
            btnUseOut.Click += (s, e) => { _tbCropTrimEnd.Text = VideoInfo.FormatTimestamp(_currentPreviewSeconds); _chkCropInlineTrim.IsChecked = true; };
            endStack.Children.Add(btnUseOut);
            Grid.SetColumn(endStack, 2);
            trimTimesGrid.Children.Add(endStack);

            trimCardStack.Children.Add(trimTimesGrid);
            stack.Children.Add(Theme.MakeCard(trimCardStack));

            // Crop Output & Encode Card
            var outStack = new StackPanel();
            outStack.Children.Add(Theme.MakeTitle("2. Quality Mode, Output Resolution & Save", 14));

            outStack.Children.Add(MakeFieldLabel("Crop Processing Mode"));
            _cbCropMode = Theme.MakeComboBox();
            _cbCropMode.Items.Add("Visually Lossless Auto (Matches Source Size & Quality — No Bloat) [Default]");
            _cbCropMode.Items.Add("Compact High Quality Crop (CQ 28 — Smaller File Size)");
            _cbCropMode.Items.Add("True Mathematical Lossless Crop (PSNR: ∞ — Archival, Very Large 20–50× File)");
            _cbCropMode.SelectedIndex = 0;
            _cbCropMode.SelectionChanged += (s, e) => { if (!_isUpdatingUi) UpdateResolutionAndBitrateUi(); };
            outStack.Children.Add(_cbCropMode);

            _lblCropModeHint = Theme.MakeMuted("", 11.5);
            _lblCropModeHint.Foreground = Theme.CyanBrush;
            _lblCropModeHint.Margin = new Thickness(0, 6, 0, 2);
            outStack.Children.Add(_lblCropModeHint);

            outStack.Children.Add(MakeFieldLabel("Output Resolution"));
            _cbCropResolution = CreateResolutionComboBox();
            _cbCropResolution.SelectionChanged += (s, e) => { if (!_isUpdatingUi) UpdateResolutionAndBitrateUi(); };
            outStack.Children.Add(_cbCropResolution);

            outStack.Children.Add(MakeFieldLabel("Video Encoder"));
            _cbCropEncoder = CreateEncoderComboBox();
            outStack.Children.Add(_cbCropEncoder);

            _chkCropFillPlayback = Theme.MakeCheckBox("Fill screen on playback (no black bars — stretches wide video to fit screen; uncheck for natural ratio)", true);
            _chkCropFillPlayback.Margin = new Thickness(0, 8, 0, 2);
            _chkCropFillPlayback.Checked += (s, e) => { if (!_isUpdatingUi) UpdateResolutionAndBitrateUi(); };
            _chkCropFillPlayback.Unchecked += (s, e) => { if (!_isUpdatingUi) UpdateResolutionAndBitrateUi(); };
            outStack.Children.Add(_chkCropFillPlayback);

            _chkCropVerifyQuality = Theme.MakeCheckBox("Verify PSNR / SSIM quality after crop (0–3s check)", true);
            _chkCropVerifyQuality.Margin = new Thickness(0, 4, 0, 2);
            outStack.Children.Add(_chkCropVerifyQuality);

            outStack.Children.Add(MakeFieldLabel("Output File"));
            _tbCropOutput = AddOutputRow(outStack, "Save Cropped Video As...", () =>
            {
                string p = _tbCropOutput.Text.Trim();
                if (!string.IsNullOrEmpty(p)) return p;
                return _video != null ? SuggestSuffixPath(_video.FilePath, "_cropped") : "";
            });

            _chkCropOverwrite = Theme.MakeCheckBox("Overwrite if file exists", false);
            _chkCropOverwrite.Margin = new Thickness(0, 8, 0, 10);
            outStack.Children.Add(_chkCropOverwrite);

            _btnRunCrop = Theme.MakeButton("Crop Video (Full-Screen, No Black Bars)", primary: true);
            _btnRunCrop.FontSize = 14;
            _btnRunCrop.Padding = new Thickness(16, 10, 16, 10);
            _btnRunCrop.Click += async (s, e) => await RunCropAsync();
            outStack.Children.Add(_btnRunCrop);

            stack.Children.Add(Theme.MakeCard(outStack, margin: new Thickness(0)));
            return stack;
        }

        private FrameworkElement BuildCompressPanel()
        {
            var stack = new StackPanel();

            var infoStack = new StackPanel();
            infoStack.Children.Add(Theme.MakeTitle("Smart Visually Lossless & Archival Compression", 14));
            infoStack.Children.Add(Theme.MakeMuted(
                "Automatically matches your uploaded or cropped video resolution (Auto) and scales bitrate cleanly to prevent file-size bloat while copying original audio & subtitles.",
                12));
            _lblCompressSourceSummary = new TextBlock
            {
                Text = "No video loaded.",
                Foreground = Theme.CyanBrush,
                FontSize = 12,
                Margin = new Thickness(0, 8, 0, 0),
                TextWrapping = TextWrapping.Wrap
            };
            infoStack.Children.Add(_lblCompressSourceSummary);
            stack.Children.Add(Theme.MakeCard(infoStack));

            var optStack = new StackPanel();
            optStack.Children.Add(Theme.MakeTitle("Compression Settings", 14));

            optStack.Children.Add(MakeFieldLabel("Compression Mode"));
            _cbCompressPreset = Theme.MakeComboBox();
            _cbCompressPreset.Items.Add("Auto Smart Compress (Visually Lossless, Smaller Size & Matches Resolution) [Default]");
            _cbCompressPreset.Items.Add("High Quality VBR (85% Source Bitrate — Matches Resolution)");
            _cbCompressPreset.Items.Add("Visually Lossless 8K VBR (24 Mbps / Max 36M)");
            _cbCompressPreset.Items.Add("Custom Bitrate VBR");
            _cbCompressPreset.Items.Add("True Mathematical Lossless (PSNR: ∞ — Archival, Very Large 20–50× File)");
            _cbCompressPreset.SelectedIndex = 0;
            _cbCompressPreset.SelectionChanged += (s, e) =>
            {
                if (_isUpdatingUi) return;
                UpdateCompressUiState();
            };
            optStack.Children.Add(_cbCompressPreset);

            _lblCompressModeHint = Theme.MakeMuted("", 11.5);
            _lblCompressModeHint.Foreground = Theme.CyanBrush;
            _lblCompressModeHint.Margin = new Thickness(0, 6, 0, 2);
            optStack.Children.Add(_lblCompressModeHint);

            optStack.Children.Add(MakeFieldLabel("Output Resolution"));
            _cbCompressResolution = CreateResolutionComboBox();
            _cbCompressResolution.SelectionChanged += (s, e) => { if (!_isUpdatingUi) UpdateCompressUiState(); };
            optStack.Children.Add(_cbCompressResolution);

            var rateGrid = new Grid { Margin = new Thickness(0, 8, 0, 4) };
            for (int i = 0; i < 3; i++) rateGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _tbTargetMbps = AddLabeledInput(rateGrid, 0, "Target (Mbps)", "12");
            _tbMaxMbps = AddLabeledInput(rateGrid, 1, "Max Rate (Mbps)", "18");
            _tbBufferMbps = AddLabeledInput(rateGrid, 2, "Buffer (Mbps)", "24");
            optStack.Children.Add(rateGrid);

            optStack.Children.Add(MakeFieldLabel("Video Encoder"));
            _cbCompressEncoder = CreateEncoderComboBox();
            optStack.Children.Add(_cbCompressEncoder);

            _chkMultipass = Theme.MakeCheckBox("2-Pass Full-Res Multipass (-multipass fullres)", true);
            _chkMultipass.Margin = new Thickness(0, 8, 0, 4);
            _chkSpatialAq = Theme.MakeCheckBox("Spatial Adaptive Quantization (-spatial-aq 1)", true);
            _chkSpatialAq.Margin = new Thickness(0, 0, 0, 4);
            _chkVerifySsim = Theme.MakeCheckBox("Verify PSNR / SSIM quality score after compression (0–3s check)", true);
            _chkVerifySsim.Margin = new Thickness(0, 0, 0, 6);

            optStack.Children.Add(_chkMultipass);
            optStack.Children.Add(_chkSpatialAq);
            optStack.Children.Add(_chkVerifySsim);

            optStack.Children.Add(MakeFieldLabel("Output File"));
            _tbCompressOutput = AddOutputRow(optStack, "Save Compressed Video As...", () =>
            {
                string p = _tbCompressOutput.Text.Trim();
                if (!string.IsNullOrEmpty(p)) return p;
                return _video != null ? SuggestSuffixPath(_video.FilePath, "_compressed") : "";
            });

            _chkCompressOverwrite = Theme.MakeCheckBox("Overwrite if file exists", false);
            _chkCompressOverwrite.Margin = new Thickness(0, 8, 0, 10);
            optStack.Children.Add(_chkCompressOverwrite);

            _btnRunCompress = Theme.MakeButton("Compress Video (Auto Match Resolution)", primary: true);
            _btnRunCompress.FontSize = 14;
            _btnRunCompress.Padding = new Thickness(16, 10, 16, 10);
            _btnRunCompress.Click += async (s, e) => await RunCompressAsync();
            optStack.Children.Add(_btnRunCompress);

            _lblCompressResultInfo = new TextBlock
            {
                Text = "",
                Foreground = Theme.SuccessBrush,
                FontSize = 12.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 10, 0, 0)
            };
            optStack.Children.Add(_lblCompressResultInfo);

            stack.Children.Add(Theme.MakeCard(optStack, margin: new Thickness(0)));
            return stack;
        }

        private void UpdateCompressUiState()
        {
            if (_cbCompressPreset == null || _tbTargetMbps == null) return;
            int idx = _cbCompressPreset.SelectedIndex;
            bool isTrueLossless = idx == 4;
            bool isAutoOrBalanced = idx == 0 || idx == 1;
            bool isCustom = idx == 3;

            int outW = _video != null ? _video.Width : 0;
            int outH = _video != null ? _video.Height : 0;
            if (_video != null && _cbCompressResolution != null)
                VideoProcessor.ResolveOutputDimensions(_video.Width, _video.Height, GetSelectedResolution(_cbCompressResolution), out outW, out outH);

            bool prev = _isUpdatingUi;
            _isUpdatingUi = true;
            try
            {
                if (isAutoOrBalanced && _video != null)
                {
                    double target = VideoProcessor.ComputeSmartTargetBitrateMbps(_video, outW, outH, compressSmaller: idx == 0);
                    _tbTargetMbps.Text = target.ToString("0.0", CultureInfo.InvariantCulture);
                    _tbMaxMbps.Text = Math.Round(target * 1.5, 1).ToString("0.0", CultureInfo.InvariantCulture);
                    _tbBufferMbps.Text = Math.Round(target * 2.0, 1).ToString("0.0", CultureInfo.InvariantCulture);
                }
                else if (idx == 2)
                {
                    _tbTargetMbps.Text = "24";
                    _tbMaxMbps.Text = "36";
                    _tbBufferMbps.Text = "48";
                }
            }
            finally
            {
                _isUpdatingUi = prev;
            }

            _tbTargetMbps.IsEnabled = !isTrueLossless && (isCustom || idx == 2 || isAutoOrBalanced);
            _tbMaxMbps.IsEnabled = !isTrueLossless && (isCustom || idx == 2 || isAutoOrBalanced);
            _tbBufferMbps.IsEnabled = !isTrueLossless && (isCustom || idx == 2 || isAutoOrBalanced);
            _tbTargetMbps.IsReadOnly = !isCustom;
            _tbMaxMbps.IsReadOnly = !isCustom;
            _tbBufferMbps.IsReadOnly = !isCustom;
            _chkMultipass.IsEnabled = !isTrueLossless;
            _chkSpatialAq.IsEnabled = !isTrueLossless;

            if (isTrueLossless)
            {
                _lblCompressModeHint.Text = "Bit-exact lossless archival mode (PSNR: ∞, QP=0). Warning: outputs very large files (often 20–50× larger than compressed inputs).";
                _lblCompressModeHint.Foreground = Theme.WarningBrush;
            }
            else if (isAutoOrBalanced)
            {
                string sizeHint = "";
                if (_video != null && _video.DurationSeconds > 0)
                {
                    double tMbps;
                    if (double.TryParse(_tbTargetMbps.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out tMbps))
                    {
                        long estBytes = (long)((tMbps + (_video.HasAudio ? 0.5 : 0)) * 1000000.0 / 8.0 * _video.DurationSeconds);
                        sizeHint = string.Format(CultureInfo.InvariantCulture, "  •  Est. size: ~{0} (Output {1}×{2})", VideoInfo.FormatBytes(estBytes), outW, outH);
                    }
                }
                _lblCompressModeHint.Text = "Auto-matched visually lossless VBR (AV1/HEVC multipass + spatial-aq) reduces file size without hurting clarity." + sizeHint;
                _lblCompressModeHint.Foreground = Theme.CyanBrush;
            }
            else
            {
                _lblCompressModeHint.Text = string.Format(CultureInfo.InvariantCulture, "Output resolution: {0}  •  High-efficiency VBR multipass.", _video != null ? (outW + "×" + outH) : "Auto");
                _lblCompressModeHint.Foreground = Theme.CyanBrush;
            }
        }

        private FrameworkElement BuildTrimPanel()
        {
            var stack = new StackPanel();

            var rangeStack = new StackPanel();
            rangeStack.Children.Add(Theme.MakeTitle("Trim Range", 14));
            rangeStack.Children.Add(Theme.MakeMuted(
                "Scrub the video preview on the left, then click Set Start or Set End (or type exact timestamps).", 12));

            var timeGrid = new Grid { Margin = new Thickness(0, 10, 0, 8) };
            timeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            timeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            timeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var sStack = new StackPanel();
            sStack.Children.Add(Theme.MakeMuted("Start Time", 11.5));
            _tbTrimStart = Theme.MakeTextBox("00:00.000");
            _tbTrimStart.TextChanged += (s, e) => UpdateTrimDurationLabel();
            sStack.Children.Add(_tbTrimStart);
            var btnSetIn = Theme.MakeButton("Set Start at Current Frame");
            btnSetIn.Margin = new Thickness(0, 6, 0, 0);
            btnSetIn.Click += (s, e) => { _tbTrimStart.Text = VideoInfo.FormatTimestamp(_currentPreviewSeconds); };
            sStack.Children.Add(btnSetIn);
            Grid.SetColumn(sStack, 0);
            timeGrid.Children.Add(sStack);

            var eStack = new StackPanel();
            eStack.Children.Add(Theme.MakeMuted("End Time", 11.5));
            _tbTrimEnd = Theme.MakeTextBox("00:00.000");
            _tbTrimEnd.TextChanged += (s, e) => UpdateTrimDurationLabel();
            eStack.Children.Add(_tbTrimEnd);
            var btnSetOut = Theme.MakeButton("Set End at Current Frame");
            btnSetOut.Margin = new Thickness(0, 6, 0, 0);
            btnSetOut.Click += (s, e) => { _tbTrimEnd.Text = VideoInfo.FormatTimestamp(_currentPreviewSeconds); };
            eStack.Children.Add(btnSetOut);
            Grid.SetColumn(eStack, 2);
            timeGrid.Children.Add(eStack);

            rangeStack.Children.Add(timeGrid);

            var rowSummary = new Grid();
            rowSummary.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            rowSummary.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _lblTrimDuration = new TextBlock
            {
                Text = "Selected clip: 00:00.000",
                Foreground = Theme.CyanBrush,
                FontSize = 12.5,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(_lblTrimDuration, 0);
            rowSummary.Children.Add(_lblTrimDuration);

            var btnResetTrim = Theme.MakeButton("Reset Full Length");
            btnResetTrim.Click += (s, e) =>
            {
                if (_video == null) return;
                _tbTrimStart.Text = VideoInfo.FormatTimestamp(0);
                _tbTrimEnd.Text = VideoInfo.FormatTimestamp(_video.DurationSeconds);
            };
            Grid.SetColumn(btnResetTrim, 1);
            rowSummary.Children.Add(btnResetTrim);

            rangeStack.Children.Add(rowSummary);
            stack.Children.Add(Theme.MakeCard(rangeStack));

            var modeStack = new StackPanel();
            modeStack.Children.Add(Theme.MakeTitle("Lossless Trim Method & Output", 14));

            _rbTrimStreamCopy = new RadioButton
            {
                Content = "Fast Lossless Trim (Stream Copy — Instant, 0% Quality Loss, exact source size)",
                IsChecked = true,
                Foreground = Theme.TextBrush,
                FontSize = 12.5,
                Margin = new Thickness(0, 8, 0, 4)
            };
            _rbTrimExactLossless = new RadioButton
            {
                Content = "Frame-Exact Mathematical Lossless Trim (PSNR: ∞ — Very Large 20–50× File)",
                Foreground = Theme.TextBrush,
                FontSize = 12.5,
                Margin = new Thickness(0, 0, 0, 4)
            };
            _rbTrimExactCompact = new RadioButton
            {
                Content = "Frame-Exact Visually Lossless Trim (High Quality CQ 28 — Compact Size)",
                Foreground = Theme.TextBrush,
                FontSize = 12.5,
                Margin = new Thickness(0, 0, 0, 8)
            };
            modeStack.Children.Add(_rbTrimStreamCopy);
            modeStack.Children.Add(_rbTrimExactLossless);
            modeStack.Children.Add(_rbTrimExactCompact);

            modeStack.Children.Add(MakeFieldLabel("Output Resolution"));
            _cbTrimResolution = CreateResolutionComboBox();
            _cbTrimResolution.SelectionChanged += (s, e) =>
            {
                if (_isUpdatingUi) return;
                if (_cbTrimResolution.SelectedIndex > 0 && _rbTrimStreamCopy.IsChecked == true)
                    _rbTrimExactCompact.IsChecked = true;
            };
            modeStack.Children.Add(_cbTrimResolution);

            modeStack.Children.Add(MakeFieldLabel("Encoder (for Frame-Exact modes)"));
            _cbTrimEncoder = CreateEncoderComboBox();
            modeStack.Children.Add(_cbTrimEncoder);

            modeStack.Children.Add(MakeFieldLabel("Output File"));
            _tbTrimOutput = AddOutputRow(modeStack, "Save Trimmed Video As...", () =>
            {
                string p = _tbTrimOutput.Text.Trim();
                if (!string.IsNullOrEmpty(p)) return p;
                return _video != null ? SuggestSuffixPath(_video.FilePath, "_trimmed") : "";
            });

            _chkTrimOverwrite = Theme.MakeCheckBox("Overwrite if file exists", false);
            _chkTrimOverwrite.Margin = new Thickness(0, 8, 0, 10);
            modeStack.Children.Add(_chkTrimOverwrite);

            _btnRunTrim = Theme.MakeButton("Trim Video (Lossless)", primary: true);
            _btnRunTrim.FontSize = 14;
            _btnRunTrim.Padding = new Thickness(16, 10, 16, 10);
            _btnRunTrim.Click += async (s, e) => await RunTrimAsync();
            modeStack.Children.Add(_btnRunTrim);

            stack.Children.Add(Theme.MakeCard(modeStack, margin: new Thickness(0)));
            return stack;
        }

        private FrameworkElement BuildJoinPanel()
        {
            var stack = new StackPanel();

            var queueStack = new StackPanel();
            queueStack.Children.Add(Theme.MakeTitle("Lossless Video Joiner (Exact Original Resolution)", 14));
            queueStack.Children.Add(Theme.MakeMuted(
                "Add 2 or more videos to merge them in their exact original resolution with lossless quality. You can drag & drop multiple videos onto the window.", 11.5));

            var toolRow = new WrapPanel { Margin = new Thickness(0, 8, 0, 8) };
            _btnJoinAdd = Theme.MakeButton("+ Add Videos...", primary: true);
            _btnJoinAdd.Margin = new Thickness(0, 0, 6, 4);
            _btnJoinAdd.Click += async (s, e) => await BrowseAndAddJoinVideosAsync();

            _btnJoinAddCurrent = Theme.MakeButton("Add Loaded Video");
            _btnJoinAddCurrent.Margin = new Thickness(0, 0, 6, 4);
            _btnJoinAddCurrent.Click += (s, e) =>
            {
                if (_video == null)
                {
                    MessageBox.Show(this, "Load a video first using Browse Video...", "No Video Loaded", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                _joinClips.Add(_video);
                RefreshJoinListUi();
            };

            _btnJoinUp = Theme.MakeButton("Move Up");
            _btnJoinUp.Padding = new Thickness(10, 7, 10, 7);
            _btnJoinUp.Margin = new Thickness(0, 0, 6, 4);
            _btnJoinUp.Click += (s, e) => MoveJoinClip(-1);

            _btnJoinDown = Theme.MakeButton("Move Down");
            _btnJoinDown.Padding = new Thickness(10, 7, 10, 7);
            _btnJoinDown.Margin = new Thickness(0, 0, 6, 4);
            _btnJoinDown.Click += (s, e) => MoveJoinClip(1);

            _btnJoinRemove = Theme.MakeButton("Remove");
            _btnJoinRemove.Padding = new Thickness(10, 7, 10, 7);
            _btnJoinRemove.Margin = new Thickness(0, 0, 6, 4);
            _btnJoinRemove.Click += (s, e) => RemoveSelectedJoinClip();

            _btnJoinClear = Theme.MakeButton("Clear All", danger: true);
            _btnJoinClear.Padding = new Thickness(10, 7, 10, 7);
            _btnJoinClear.Margin = new Thickness(0, 0, 0, 4);
            _btnJoinClear.Click += (s, e) =>
            {
                _joinClips.Clear();
                RefreshJoinListUi();
            };

            toolRow.Children.Add(_btnJoinAdd);
            toolRow.Children.Add(_btnJoinAddCurrent);
            toolRow.Children.Add(_btnJoinUp);
            toolRow.Children.Add(_btnJoinDown);
            toolRow.Children.Add(_btnJoinRemove);
            toolRow.Children.Add(_btnJoinClear);
            queueStack.Children.Add(toolRow);

            _lbJoinClips = new ListBox
            {
                ItemsSource = _joinDisplayItems,
                DisplayMemberPath = "DisplayText",
                Height = 165,
                Background = Theme.SurfaceBrush,
                Foreground = Theme.TextBrush,
                BorderBrush = Theme.BorderBrush,
                BorderThickness = new Thickness(1),
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 11.8
            };
            queueStack.Children.Add(_lbJoinClips);

            _lblJoinSummary = new TextBlock
            {
                Text = "Clips: 0  •  Total Duration: 00:00.000  •  Total Size: 0 B",
                Foreground = Theme.CyanBrush,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 7, 0, 6)
            };
            queueStack.Children.Add(_lblJoinSummary);

            _joinCompatBanner = new Border
            {
                Background = Theme.SurfaceBrush,
                BorderBrush = Theme.BorderBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(10, 7, 10, 7)
            };
            _lblJoinCompat = new TextBlock
            {
                Text = "Add at least 2 videos to check stream compatibility.",
                Foreground = Theme.MutedBrush,
                FontSize = 11.8,
                TextWrapping = TextWrapping.Wrap
            };
            _joinCompatBanner.Child = _lblJoinCompat;
            queueStack.Children.Add(_joinCompatBanner);

            stack.Children.Add(Theme.MakeCard(queueStack));

            var modeStack = new StackPanel();
            modeStack.Children.Add(Theme.MakeTitle("Join Quality & Resolution Settings", 14));

            _rbJoinStreamCopy = new RadioButton
            {
                Content = "Fast Lossless Join — Stream Copy (Zero re-encode, instant, exact original quality & resolution)",
                IsChecked = true,
                Foreground = Theme.TextBrush,
                FontSize = 12.2,
                Margin = new Thickness(0, 8, 0, 4)
            };
            _rbJoinTrueLossless = new RadioButton
            {
                Content = "True Mathematical Lossless Re-encode (PSNR: ∞, exact resolution — for mixed formats/resolutions)",
                Foreground = Theme.TextBrush,
                FontSize = 12.2,
                Margin = new Thickness(0, 0, 0, 8)
            };
            _rbJoinStreamCopy.Checked += (s, e) => UpdateJoinUiState();
            _rbJoinTrueLossless.Checked += (s, e) => UpdateJoinUiState();
            modeStack.Children.Add(_rbJoinStreamCopy);
            modeStack.Children.Add(_rbJoinTrueLossless);

            modeStack.Children.Add(MakeFieldLabel("Output Resolution"));
            _cbJoinResolution = CreateResolutionComboBox();
            SetResolutionAutoLabel(_cbJoinResolution, "Auto (Exact Source Resolution)");
            _cbJoinResolution.SelectionChanged += (s, e) => { if (!_isUpdatingUi) UpdateJoinUiState(); };
            modeStack.Children.Add(_cbJoinResolution);

            modeStack.Children.Add(MakeFieldLabel("Encoder (for True Lossless Re-encode mode)"));
            _cbJoinEncoder = CreateEncoderComboBox();
            modeStack.Children.Add(_cbJoinEncoder);

            _lblJoinModeHint = Theme.MakeMuted("Stream Copy preserves exact original resolution, bitrate, HDR metadata, audio, and frame data with ZERO quality loss.", 11.5);
            _lblJoinModeHint.Margin = new Thickness(0, 6, 0, 6);
            modeStack.Children.Add(_lblJoinModeHint);

            modeStack.Children.Add(MakeFieldLabel("Output File"));
            _tbJoinOutput = AddOutputRow(modeStack, "Save Joined Video As...", () =>
            {
                string p = _tbJoinOutput.Text.Trim();
                if (!string.IsNullOrEmpty(p)) return p;
                if (_joinClips.Count > 0) return SuggestSuffixPath(_joinClips[0].FilePath, "_joined");
                return _video != null ? SuggestSuffixPath(_video.FilePath, "_joined") : "";
            });

            var checks = new WrapPanel { Margin = new Thickness(0, 8, 0, 10) };
            _chkJoinVerify = Theme.MakeCheckBox("Verify PSNR / SSIM (first clip)", false);
            _chkJoinVerify.Margin = new Thickness(0, 0, 14, 4);
            _chkJoinOverwrite = Theme.MakeCheckBox("Overwrite if file exists", false);
            checks.Children.Add(_chkJoinVerify);
            checks.Children.Add(_chkJoinOverwrite);
            modeStack.Children.Add(checks);

            _btnRunJoin = Theme.MakeButton("Join Videos (Lossless)", primary: true);
            _btnRunJoin.FontSize = 14;
            _btnRunJoin.Padding = new Thickness(16, 10, 16, 10);
            _btnRunJoin.Click += async (s, e) => await RunJoinAsync();
            modeStack.Children.Add(_btnRunJoin);

            stack.Children.Add(Theme.MakeCard(modeStack, margin: new Thickness(0)));
            UpdateJoinUiState();
            return stack;
        }

        private async Task BrowseAndAddJoinVideosAsync()
        {
            if (_ffmpeg == null || !_ffmpeg.IsValid)
            {
                MessageBox.Show(this, "FFmpeg was not found. Please configure FFmpeg in Settings first.", "Missing FFmpeg", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var ofd = new OpenFileDialog
            {
                Title = "Select 2 or More Videos to Join",
                Multiselect = true,
                Filter = "Video Files|*.mkv;*.mp4;*.mov;*.avi;*.webm;*.m4v;*.ts;*.mts|All Files|*.*"
            };
            if (ofd.ShowDialog(this) == true && ofd.FileNames.Length > 0)
            {
                await AddJoinVideoPathsAsync(ofd.FileNames);
            }
        }

        private async Task AddJoinVideoPathsAsync(IEnumerable<string> paths)
        {
            if (_ffmpeg == null || !_ffmpeg.IsValid)
            {
                MessageBox.Show(this, "FFmpeg was not found. Please configure FFmpeg in Settings first.", "Missing FFmpeg", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            SetBusy(true, "Inspecting video clips for joining...");
            var errors = new List<string>();
            int added = 0;

            try
            {
                foreach (string p in paths)
                {
                    if (!File.Exists(p) || VideoProcessor.IsTempWorkingFile(p)) continue;
                    try
                    {
                        VideoInfo info = await VideoProcessor.ProbeVideoAsync(_ffmpeg, p, CancellationToken.None);
                        _joinClips.Add(info);
                        added++;
                    }
                    catch (Exception ex)
                    {
                        errors.Add(System.IO.Path.GetFileName(p) + ": " + ex.Message);
                    }
                }
            }
            finally
            {
                RefreshJoinListUi();
                SetBusy(false, added > 0 ? string.Format(CultureInfo.InvariantCulture, "Added {0} video(s) to Join queue.", added) : "Ready.");
            }

            if (errors.Count > 0)
            {
                MessageBox.Show(this, "Some files could not be added:\n\n" + string.Join("\n", errors.ToArray()),
                    "Joiner Import Warning", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void MoveJoinClip(int delta)
        {
            int idx = _lbJoinClips.SelectedIndex;
            if (idx < 0 || idx >= _joinClips.Count) return;
            int target = idx + delta;
            if (target < 0 || target >= _joinClips.Count) return;
            VideoInfo item = _joinClips[idx];
            _joinClips.RemoveAt(idx);
            _joinClips.Insert(target, item);
            RefreshJoinListUi();
            _lbJoinClips.SelectedIndex = target;
        }

        private void RemoveSelectedJoinClip()
        {
            int idx = _lbJoinClips.SelectedIndex;
            if (idx < 0 || idx >= _joinClips.Count) return;
            _joinClips.RemoveAt(idx);
            RefreshJoinListUi();
            if (_joinClips.Count > 0)
                _lbJoinClips.SelectedIndex = Math.Min(idx, _joinClips.Count - 1);
        }

        private void RefreshJoinListUi()
        {
            _joinDisplayItems.Clear();
            double totalDur = 0;
            long totalSize = 0;

            for (int i = 0; i < _joinClips.Count; i++)
            {
                VideoInfo c = _joinClips[i];
                totalDur += Math.Max(0, c.DurationSeconds);
                totalSize += Math.Max(0, c.FileSizeBytes);
                _joinDisplayItems.Add(new JoinClipItem { Index = i + 1, Info = c });
            }

            string refRes = _joinClips.Count > 0
                ? string.Format(CultureInfo.InvariantCulture, "  •  Output Res: {0}×{1}", _joinClips[0].Width, _joinClips[0].Height)
                : "";

            _lblJoinSummary.Text = string.Format(CultureInfo.InvariantCulture,
                "Clips: {0}  •  Total Duration: {1}  •  Total Size: {2}{3}",
                _joinClips.Count, VideoInfo.FormatTimestamp(totalDur), VideoInfo.FormatBytes(totalSize), refRes);

            if (_joinClips.Count > 0)
            {
                SetResolutionAutoLabel(_cbJoinResolution,
                    string.Format(CultureInfo.InvariantCulture, "Auto ({0}×{1} — Exact Source)", _joinClips[0].Width, _joinClips[0].Height));
                if (string.IsNullOrWhiteSpace(_tbJoinOutput.Text))
                    _tbJoinOutput.Text = SuggestSuffixPath(_joinClips[0].FilePath, "_joined");
            }
            else
            {
                SetResolutionAutoLabel(_cbJoinResolution, "Auto (Exact Source Resolution)");
            }

            JoinCompatibilityReport compat = VideoProcessor.AnalyzeJoinCompatibility(_joinClips);
            _lblJoinCompat.Text = compat.SummaryMessage;
            if (_joinClips.Count < 2)
            {
                _lblJoinCompat.Foreground = Theme.MutedBrush;
                _joinCompatBanner.BorderBrush = Theme.BorderBrush;
            }
            else if (compat.CanStreamCopy)
            {
                _lblJoinCompat.Foreground = Theme.SuccessBrush;
                _joinCompatBanner.BorderBrush = Theme.SuccessBrush;
                _rbJoinStreamCopy.IsChecked = true;
            }
            else
            {
                _lblJoinCompat.Foreground = Theme.WarningBrush;
                _joinCompatBanner.BorderBrush = Theme.WarningBrush;
                _rbJoinTrueLossless.IsChecked = true;
            }

            UpdateJoinUiState();
        }

        private void UpdateJoinUiState()
        {
            if (_rbJoinStreamCopy == null || _cbJoinResolution == null || _cbJoinEncoder == null) return;
            bool isCopy = _rbJoinStreamCopy.IsChecked == true;
            _cbJoinResolution.IsEnabled = !isCopy;
            _cbJoinEncoder.IsEnabled = !isCopy;

            if (isCopy)
            {
                _lblJoinModeHint.Text = "Stream Copy: Instant, zero re-encoding, bit-exact original quality and exact original resolution.";
            }
            else if (_joinClips.Count > 0)
            {
                int outW, outH;
                VideoProcessor.ResolveOutputDimensions(_joinClips[0].Width, _joinClips[0].Height, GetSelectedResolution(_cbJoinResolution), out outW, out outH);
                _lblJoinModeHint.Text = string.Format(CultureInfo.InvariantCulture,
                    "True Mathematical Lossless (PSNR: ∞) at {0}×{1}. Mixed-resolution clips are centered with aspect ratio preserved (no distortion).",
                    outW, outH);
            }
            else
            {
                _lblJoinModeHint.Text = "True Mathematical Lossless (PSNR: ∞) preserves exact source resolution with zero visual or compression loss.";
            }
        }

        private async Task RunJoinAsync()
        {
            if (_ffmpeg == null || !_ffmpeg.IsValid)
            {
                MessageBox.Show(this, "FFmpeg is not configured.", "FFmpeg Missing", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (_joinClips.Count < 2)
            {
                MessageBox.Show(this, "Please add at least 2 videos to join.", "Need More Clips", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            JoinCompatibilityReport compat = VideoProcessor.AnalyzeJoinCompatibility(_joinClips);
            bool useStreamCopy = _rbJoinStreamCopy.IsChecked == true;

            if (useStreamCopy && !compat.CanStreamCopy)
            {
                MessageBoxResult r = MessageBox.Show(this,
                    "The selected videos have different properties:\n• " + string.Join("\n• ", compat.Differences.ToArray()) +
                    "\n\nStream Copy may produce glitches or fail.\n\nClick YES to automatically switch to True Mathematical Lossless Re-encode (PSNR: ∞, exact " +
                    _joinClips[0].Width + "×" + _joinClips[0].Height + " resolution).\nClick NO to try Stream Copy anyway.\nClick CANCEL to abort.",
                    "Mixed Video Properties Detected", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning);

                if (r == MessageBoxResult.Cancel) return;
                if (r == MessageBoxResult.Yes)
                {
                    useStreamCopy = false;
                    _rbJoinTrueLossless.IsChecked = true;
                }
            }

            string outPath = _tbJoinOutput.Text.Trim();
            if (string.IsNullOrEmpty(outPath))
            {
                outPath = SuggestSuffixPath(_joinClips[0].FilePath, "_joined", useStreamCopy ? null : ".mkv");
                _tbJoinOutput.Text = outPath;
            }

            var opts = new JoinJobOptions
            {
                Clips = new List<VideoInfo>(_joinClips),
                Mode = useStreamCopy ? JoinMode.StreamCopy : JoinMode.TrueLosslessReencode,
                OutputResolution = GetSelectedResolution(_cbJoinResolution),
                Encoder = GetSelectedEncoder(_cbJoinEncoder),
                VerifyQuality = _chkJoinVerify.IsChecked == true,
                OutputPath = outPath,
                Overwrite = _chkJoinOverwrite.IsChecked == true
            };

            _jobCts = new CancellationTokenSource();
            SetBusy(true, useStreamCopy ? "Joining videos (Lossless Stream Copy)..." : "Joining videos (True Mathematical Lossless)...");

            var prog = new Progress<JobProgress>(p =>
            {
                _progressBar.Value = p.Fraction * 100.0;
                _lblProgressStatus.Text = p.StatusText;
            });

            JobResult res = await VideoProcessor.RunJoinJobAsync(_ffmpeg, opts, _caps, compat, prog, _jobCts.Token);
            SetBusy(false, res.Success ? "Join completed!" : (res.Cancelled ? "Join cancelled." : "Join failed."));

            if (!res.Success)
            {
                if (!res.Cancelled)
                    MessageBox.Show(this, "Join failed:\n\n" + res.ErrorMessage, "Join Error", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            _lastOutputPath = res.OutputPath;
            _btnOpenFolder.IsEnabled = true;
            _btnPlayOutput.IsEnabled = true;
            _progressBar.Value = 100;

            string resText = res.OutputInfo != null
                ? string.Format(CultureInfo.InvariantCulture, "{0}×{1} @ {2:0.##} fps", res.OutputInfo.Width, res.OutputInfo.Height, res.OutputInfo.Fps)
                : string.Format(CultureInfo.InvariantCulture, "{0}×{1}", _joinClips[0].Width, _joinClips[0].Height);
            string szText = res.OutputInfo != null
                ? VideoInfo.FormatBytes(res.OutputInfo.FileSizeBytes)
                : (File.Exists(res.OutputPath) ? VideoInfo.FormatBytes(new FileInfo(res.OutputPath).Length) : "?");
            string durText = res.OutputInfo != null ? VideoInfo.FormatTimestamp(res.OutputInfo.DurationSeconds) : "?";
            string ssimLine = string.IsNullOrEmpty(res.SsimSummary) ? "" : ("\nQuality: " + res.SsimSummary);

            _lblProgressStatus.Text = string.Format(CultureInfo.InvariantCulture,
                "Joined {0} videos ({1} • {2} • {3}) in {4:mm\\:ss}",
                _joinClips.Count, resText, durText, szText, res.Elapsed);

            MessageBox.Show(this,
                string.Format(CultureInfo.InvariantCulture,
                    "Video join completed successfully!\n\nSaved to:\n{0}\n\nClips Joined: {1}\nResolution: {2}\nDuration: {3}\nFile Size: {4}\nMode: {5}\nElapsed: {6:mm\\:ss}{7}",
                    res.OutputPath, _joinClips.Count, resText, durText, szText,
                    useStreamCopy ? "Fast Lossless Stream Copy (Bit-Exact)" : "True Mathematical Lossless (PSNR: ∞)",
                    res.Elapsed, ssimLine),
                "Join Complete", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private TextBox AddMarginEditor(Grid parent, int col, string label)
        {
            var stack = new StackPanel { Margin = new Thickness(col > 0 ? 6 : 0, 0, 0, 0) };
            stack.Children.Add(Theme.MakeMuted(label, 11.5));
            var tb = Theme.MakeTextBox("0");
            Grid.SetColumn(stack, col);
            stack.Children.Add(tb);
            parent.Children.Add(stack);
            return tb;
        }

        private TextBox AddLabeledInput(Grid parent, int col, string label, string defaultVal)
        {
            var stack = new StackPanel { Margin = new Thickness(col > 0 ? 6 : 0, 0, 0, 0) };
            stack.Children.Add(Theme.MakeMuted(label, 11.5));
            var tb = Theme.MakeTextBox(defaultVal);
            stack.Children.Add(tb);
            Grid.SetColumn(stack, col);
            parent.Children.Add(stack);
            return tb;
        }

        private TextBlock MakeFieldLabel(string text)
        {
            var t = Theme.MakeMuted(text, 12);
            t.Margin = new Thickness(0, 8, 0, 3);
            return t;
        }

        private ComboBox CreateEncoderComboBox()
        {
            var cb = Theme.MakeComboBox();
            cb.Items.Add("Auto (Best Available for Mode — Lossless HEVC NVENC / AV1 VBR)");
            cb.Items.Add("HEVC NVENC (NVIDIA GPU, up to 8K — supports Lossless & VBR)");
            cb.Items.Add("AV1 NVENC (RTX 40-series — VBR / CQ modes)");
            cb.Items.Add("H.264 NVENC (NVIDIA GPU, up to 4K)");
            cb.Items.Add("x265 (CPU — supports Lossless & VBR)");
            cb.Items.Add("x264 (CPU — supports Lossless & VBR)");
            cb.Items.Add("FFV1 (CPU Archival Lossless MKV)");
            cb.Items.Add("SVT-AV1 (CPU — VBR / CQ modes)");
            cb.SelectedIndex = 0;
            return cb;
        }

        private EncoderChoice GetSelectedEncoder(ComboBox cb)
        {
            switch (cb.SelectedIndex)
            {
                case 1: return EncoderChoice.HevcNvenc;
                case 2: return EncoderChoice.Av1Nvenc;
                case 3: return EncoderChoice.H264Nvenc;
                case 4: return EncoderChoice.X265Cpu;
                case 5: return EncoderChoice.X264Cpu;
                case 6: return EncoderChoice.Ffv1Cpu;
                case 7: return EncoderChoice.SvtAv1Cpu;
                default: return EncoderChoice.Auto;
            }
        }

        private ComboBox CreateResolutionComboBox()
        {
            var cb = Theme.MakeComboBox();
            cb.Items.Add("Auto (Match Video Resolution)");
            cb.Items.Add("8K UHD (7680×4320)");
            cb.Items.Add("4K UHD (3840×2160)");
            cb.Items.Add("1440p QHD (2560×1440)");
            cb.Items.Add("1080p Full HD (1920×1080)");
            cb.Items.Add("720p HD (1280×720)");
            cb.SelectedIndex = 0;
            return cb;
        }

        private static OutputResolutionPreset GetSelectedResolution(ComboBox cb)
        {
            if (cb == null) return OutputResolutionPreset.Auto;
            switch (cb.SelectedIndex)
            {
                case 1: return OutputResolutionPreset.Uhd8K;
                case 2: return OutputResolutionPreset.Uhd4K;
                case 3: return OutputResolutionPreset.Qhd1440p;
                case 4: return OutputResolutionPreset.Fhd1080p;
                case 5: return OutputResolutionPreset.Hd720p;
                default: return OutputResolutionPreset.Auto;
            }
        }

        private void SetResolutionAutoLabel(ComboBox cb, string label)
        {
            if (cb == null || cb.Items.Count == 0) return;
            int prevIdx = cb.SelectedIndex;
            bool prev = _isUpdatingUi;
            _isUpdatingUi = true;
            try
            {
                cb.Items[0] = label;
                cb.SelectedIndex = prevIdx >= 0 ? prevIdx : 0;
            }
            finally
            {
                _isUpdatingUi = prev;
            }
        }

        private void UpdateResolutionAndBitrateUi()
        {
            if (_video == null)
            {
                SetResolutionAutoLabel(_cbCropResolution, "Auto (Match Cropped Video Resolution)");
                SetResolutionAutoLabel(_cbCompressResolution, "Auto (Match Uploaded / Cropped Video Resolution)");
                SetResolutionAutoLabel(_cbTrimResolution, "Auto (Match Uploaded / Cropped Video Resolution)");
                if (_lblCropModeHint != null)
                {
                    _lblCropModeHint.Text = "Smart Auto matches your source quality & cropped dimensions without multi-GB size bloat.";
                    _lblCropModeHint.Foreground = Theme.CyanBrush;
                }
                return;
            }

            int cropBaseW = _cropBox != null ? _cropBox.Width : _video.Width;
            int cropBaseH = _cropBox != null ? _cropBox.Height : _video.Height;
            string cropAspectTag = _cropBox != null ? _cropBox.AspectRatioLabel : "";
            bool fillPlayback = _chkCropFillPlayback != null && _chkCropFillPlayback.IsChecked == true;
            bool isNear16x9 = _cropBox != null && _cropBox.IsApproximately16x9;
            OutputResolutionPreset cropResPreset = GetSelectedResolution(_cbCropResolution);
            bool allowCropUpscale = (fillPlayback || isNear16x9) && cropResPreset != OutputResolutionPreset.Auto;

            SetResolutionAutoLabel(_cbCropResolution,
                string.Format(CultureInfo.InvariantCulture, "Auto (Match Cropped Video — {0}×{1}, {2})", cropBaseW, cropBaseH, cropAspectTag));
            SetResolutionAutoLabel(_cbCompressResolution,
                string.Format(CultureInfo.InvariantCulture, "Auto (Match Video Resolution — {0}×{1})", _video.Width, _video.Height));
            SetResolutionAutoLabel(_cbTrimResolution,
                string.Format(CultureInfo.InvariantCulture, "Auto (Match Video Resolution — {0}×{1})", _video.Width, _video.Height));

            if (_lblCropModeHint != null && _cbCropMode != null)
            {
                int outW, outH;
                if (fillPlayback)
                    VideoProcessor.ResolveFill16x9Dimensions(cropBaseW, cropBaseH, cropResPreset, out outW, out outH);
                else
                    VideoProcessor.ResolveOutputDimensions(cropBaseW, cropBaseH, cropResPreset, out outW, out outH, allowCropUpscale);
                string outAspectLabel = fillPlayback ? "Fill Screen — No Bars, SAR 1:1" : ("Natural " + cropAspectTag);
                int idx = _cbCropMode.SelectedIndex;
                if (idx == 0)
                {
                    double smartMbps = VideoProcessor.ComputeSmartTargetBitrateMbps(_video, outW, outH, compressSmaller: false);
                    long estBytes = _video.DurationSeconds > 0
                        ? (long)((smartMbps + (_video.HasAudio ? 0.5 : 0)) * 1000000.0 / 8.0 * _video.DurationSeconds)
                        : 0;
                    _lblCropModeHint.Text = estBytes > 0
                        ? string.Format(CultureInfo.InvariantCulture,
                            "Smart Auto: ~{0:0.0} Mbps  •  Est. size: ~{1} (vs {2} source)  •  Output: {3}×{4} ({5})",
                            smartMbps, VideoInfo.FormatBytes(estBytes), VideoInfo.FormatBytes(_video.FileSizeBytes), outW, outH, outAspectLabel)
                        : string.Format(CultureInfo.InvariantCulture, "Smart Auto: ~{0:0.0} Mbps  •  Output: {1}×{2} ({3})", smartMbps, outW, outH, outAspectLabel);
                    _lblCropModeHint.Foreground = Theme.CyanBrush;
                }
                else if (idx == 1)
                {
                    _lblCropModeHint.Text = string.Format(CultureInfo.InvariantCulture,
                        "Constant Quality CQ 28 mode  •  Output: {0}×{1} ({2})  •  Compact visually lossless file.", outW, outH, outAspectLabel);
                    _lblCropModeHint.Foreground = Theme.CyanBrush;
                }
                else
                {
                    _lblCropModeHint.Text = string.Format(CultureInfo.InvariantCulture,
                        "True Mathematical Lossless (PSNR: ∞, QP=0)  •  Output: {0}×{1} ({2})  •  Warning: creates huge archival files (20–50× larger than source).", outW, outH, outAspectLabel);
                    _lblCropModeHint.Foreground = Theme.WarningBrush;
                }
            }
            if (_btnRunCrop != null)
            {
                _btnRunCrop.Content = "Crop Video (Full-Screen, No Black Bars)";
            }
        }

        private TextBox AddOutputRow(StackPanel parent, string dialogTitle, Func<string> defaultPathProvider)
        {
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var tb = Theme.MakeTextBox("");
            Grid.SetColumn(tb, 0);
            row.Children.Add(tb);

            var btn = Theme.MakeButton("Save As...");
            btn.Margin = new Thickness(8, 0, 0, 0);
            btn.Click += (s, e) =>
            {
                string current = defaultPathProvider();
                var sfd = new SaveFileDialog
                {
                    Title = dialogTitle,
                    Filter = "Matroska Video (*.mkv)|*.mkv|MP4 Video (*.mp4)|*.mp4|MOV Video (*.mov)|*.mov|All Files (*.*)|*.*",
                    FileName = string.IsNullOrEmpty(current) ? "output.mkv" : System.IO.Path.GetFileName(current),
                    InitialDirectory = string.IsNullOrEmpty(current) ? "" : (System.IO.Path.GetDirectoryName(current) ?? "")
                };
                if (sfd.ShowDialog(this) == true) tb.Text = sfd.FileName;
            };
            Grid.SetColumn(btn, 1);
            row.Children.Add(btn);
            parent.Children.Add(row);
            return tb;
        }

        private void SwitchTab(int index)
        {
            _activeTabIndex = index;
            _panelCrop.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
            _panelCompress.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;
            _panelTrim.Visibility = index == 2 ? Visibility.Visible : Visibility.Collapsed;
            if (_panelJoin != null) _panelJoin.Visibility = index == 3 ? Visibility.Visible : Visibility.Collapsed;

            StyleTabButton(_tabBtnCrop, index == 0);
            StyleTabButton(_tabBtnCompress, index == 1);
            StyleTabButton(_tabBtnTrim, index == 2);
            if (_tabBtnJoin != null) StyleTabButton(_tabBtnJoin, index == 3);

            RedrawCropOverlay();
        }

        private static void StyleTabButton(Button btn, bool active)
        {
            btn.Background = active ? Theme.AccentBrush : Theme.SurfaceBrush;
            btn.BorderBrush = active ? Theme.AccentBrush : Theme.BorderBrush;
            btn.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
        }

        private async Task InitializeEngineAsync()
        {
            _ffmpeg = FfmpegLocator.Locate();
            if (!_ffmpeg.IsValid)
            {
                _lblEngineBadge.Text = "FFmpeg Missing — Click Settings";
                _lblEngineBadge.Foreground = Theme.DangerBrush;
                _lblProgressStatus.Text = "FFmpeg not found. Open FFmpeg Settings to locate ffmpeg.exe.";
                return;
            }

            _lblEngineBadge.Text = _ffmpeg.SourceLabel + " • Probing GPU...";
            _lblEngineBadge.Foreground = Theme.CyanBrush;
            try
            {
                _caps = await VideoProcessor.DetectEncodersAsync(_ffmpeg, CancellationToken.None);
                _lblEngineBadge.Text = _ffmpeg.SourceLabel + "  •  " + _caps.DescribeBest();
            }
            catch
            {
                _caps = new EncoderCapabilities();
                _lblEngineBadge.Text = _ffmpeg.SourceLabel;
            }
        }

        private void OnWindowDragEnter(object sender, DragEventArgs e)
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
                e.Effects = DragDropEffects.Copy;
            else
                e.Effects = DragDropEffects.None;
            e.Handled = true;
        }

        private async void OnWindowDrop(object sender, DragEventArgs e)
        {
            if (_isBusy) return;
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null || files.Length == 0) return;
            var existing = files.Where(f => File.Exists(f)).ToList();
            if (existing.Count == 0) return;
            if (existing.Count > 1 || _activeTabIndex == 3)
            {
                SwitchTab(3);
                await AddJoinVideoPathsAsync(existing);
                return;
            }
            await LoadVideoAsync(existing[0]);
        }

        private async Task BrowseVideoAsync()
        {
            if (_isBusy) return;
            var ofd = new OpenFileDialog
            {
                Title = "Select Video File",
                Filter = "Video Files|*.mkv;*.mp4;*.mov;*.avi;*.webm;*.m4v;*.ts;*.mts|All Files|*.*"
            };
            if (ofd.ShowDialog(this) == true)
            {
                await LoadVideoAsync(ofd.FileName);
            }
        }

        private async Task LoadVideoAsync(string path)
        {
            if (_ffmpeg == null || !_ffmpeg.IsValid)
            {
                MessageBox.Show(this, "FFmpeg was not found. Please configure FFmpeg in Settings first.", "Missing FFmpeg", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string cleanPath = (path ?? "").Trim().Trim('"');
            if (string.IsNullOrEmpty(cleanPath)) return;

            if (VideoProcessor.IsTempWorkingFile(cleanPath))
            {
                MessageBox.Show(this,
                    "The selected file is a temporary Priexo working file (.priexo_tmp).\nPlease select your original source video file instead.",
                    "Temporary File Ignored", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!File.Exists(cleanPath))
            {
                MessageBox.Show(this, "Video file was not found:\n" + cleanPath, "File Not Found", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                SetBusy(true, "Probing video metadata...");
                _video = await VideoProcessor.ProbeVideoAsync(_ffmpeg, cleanPath, CancellationToken.None);
                ApplyLoadedVideoToUi();

                await RefreshPreviewAsync();
                if (_rbCropManual != null && _rbCropManual.IsChecked == true)
                {
                    _lblDetectSummary.Text = "Manual crop mode active: drag borders or draw a box directly on the preview frame, or adjust sliders below.";
                    _lblDetectSummary.Foreground = Theme.CyanBrush;
                    RedrawCropOverlay();
                }
                else
                {
                    await RunBlackBarDetectionAsync();
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Failed to load video:\n" + ex.Message, "Load Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                SetBusy(false, "Ready.");
            }
        }

        private void ApplyLoadedVideoToUi()
        {
            if (_video == null) return;
            _isUpdatingUi = true;
            try
            {
                _tbSourcePath.Text = _video.FilePath;
                _lblVideoInfo.Text = _video.SummaryText;
                _lblCompressSourceSummary.Text = string.Format(
                    CultureInfo.InvariantCulture,
                    "Input: {0}  •  Resolution: {1}×{2}  •  Current Size: {3}",
                    _video.FileName, _video.Width, _video.Height, VideoInfo.FormatBytes(_video.FileSizeBytes));

                _scrubSlider.Maximum = Math.Max(0.1, _video.DurationSeconds);
                _currentPreviewSeconds = Math.Min(30.0, _video.DurationSeconds * 0.25);
                _scrubSlider.Value = _currentPreviewSeconds;
                _scrubSlider.IsEnabled = true;
                _lblScrubTime.Text = VideoInfo.FormatTimestamp(_currentPreviewSeconds);

                double maxBarH = Math.Max(2, _video.Height - 64);
                _slTopBar.Maximum = maxBarH;
                _slBottomBar.Maximum = maxBarH;
                _slTopBar.IsEnabled = true;
                _slBottomBar.IsEnabled = true;

                string startTxt = VideoInfo.FormatTimestamp(0);
                string endTxt = VideoInfo.FormatTimestamp(_video.DurationSeconds);
                _tbTrimStart.Text = startTxt;
                _tbTrimEnd.Text = endTxt;
                _tbCropTrimStart.Text = startTxt;
                _tbCropTrimEnd.Text = endTxt;

                _tbCropOutput.Text = SuggestSuffixPath(_video.FilePath, "_cropped", ".mkv");
                _tbCompressOutput.Text = SuggestSuffixPath(_video.FilePath, "_compressed", ".mkv");
                _tbTrimOutput.Text = SuggestSuffixPath(_video.FilePath, "_trimmed", null);
                _lblCompressResultInfo.Text = "";

                if (_cbCropResolution != null) _cbCropResolution.SelectedIndex = 0;
                if (_cbCompressResolution != null) _cbCompressResolution.SelectedIndex = 0;
                if (_cbTrimResolution != null) _cbTrimResolution.SelectedIndex = 0;

                _detectedActiveBox = null;
                _cropBox = new CropBox
                {
                    SourceWidth = _video.Width,
                    SourceHeight = _video.Height,
                    X = 0,
                    Y = 0,
                    Width = _video.Width & ~1,
                    Height = _video.Height & ~1
                };
                SyncCropInputsFromBox();
            }
            finally
            {
                _isUpdatingUi = false;
            }

            UpdateTrimDurationLabel();
            UpdateResolutionAndBitrateUi();
            UpdateCompressUiState();
        }

        private async Task RunBlackBarDetectionAsync()
        {
            if (_video == null || _ffmpeg == null || !_ffmpeg.IsValid) return;

            bool prevBusy = _isBusy;
            try
            {
                if (!prevBusy) SetBusy(true, "Detecting black bars across video...");
                var status = new Progress<string>(msg => _lblProgressStatus.Text = msg);
                _detectedActiveBox = await BlackBarDetector.DetectAsync(_ffmpeg, _video, status, CancellationToken.None);
                ApplyDetectedBoxForCurrentMode();
                await RefreshPreviewAsync();
                RedrawCropOverlay();
            }
            catch (Exception ex)
            {
                _lblDetectSummary.Text = "Detection error: " + ex.Message;
                _lblDetectSummary.Foreground = Theme.DangerBrush;
            }
            finally
            {
                if (!prevBusy) SetBusy(false, "Black-bar detection complete.");
            }
        }

        private void ApplyDetectedBoxForCurrentMode()
        {
            if (_detectedActiveBox == null) return;
            // Always select the exact full active area (black bars removed, NO 16:9 side-crop).
            _cropBox = _detectedActiveBox.Clone();

            _isUpdatingUi = true;
            SyncCropInputsFromBox();
            _isUpdatingUi = false;

            _lblDetectSummary.Text = _cropBox.Diagnostics;
            _lblDetectSummary.Foreground = _cropBox.HasBarsToRemove ? Theme.CyanBrush : Theme.MutedBrush;
            UpdateResolutionAndBitrateUi();
            RedrawCropOverlay();
        }

        private async Task ApplyFit16x9Async()
        {
            if (_video == null) return;
            CropBox baseBox = _cropBox != null
                ? _cropBox.Clone()
                : new CropBox
                {
                    SourceWidth = _video.Width,
                    SourceHeight = _video.Height,
                    X = 0,
                    Y = 0,
                    Width = _video.Width & ~1,
                    Height = _video.Height & ~1
                };
            int top = ParseNonNegInt(_tbTopBar.Text) & ~1;
            int bottom = ParseNonNegInt(_tbBottomBar.Text) & ~1;
            int left = ParseNonNegInt(_tbLeftBar.Text) & ~1;
            int right = ParseNonNegInt(_tbRightBar.Text) & ~1;
            int curW = (_video.Width - left - right) & ~1;
            int curH = (_video.Height - top - bottom) & ~1;
            if (curW >= 64 && curH >= 64)
            {
                baseBox.X = left;
                baseBox.Y = top;
                baseBox.Width = curW;
                baseBox.Height = curH;
            }

            _cropBox = BlackBarDetector.FitBoxToAspectRatio(baseBox, 16.0 / 9.0);
            _isUpdatingUi = true;
            SyncCropInputsFromBox();
            _isUpdatingUi = false;

            _lblDetectSummary.Text = _cropBox.Diagnostics;
            _lblDetectSummary.Foreground = Theme.CyanBrush;
            UpdateResolutionAndBitrateUi();
            await RefreshPreviewAsync();
            RedrawCropOverlay();
        }

        private Grid BuildMarginSliderRow(string label, out Slider slider)
        {
            var row = new Grid { Margin = new Thickness(0, 6, 0, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(112) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var lbl = Theme.MakeMuted(label, 11.5);
            lbl.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(lbl, 0);
            row.Children.Add(lbl);

            slider = new Slider
            {
                Minimum = 0,
                Maximum = 500,
                Value = 0,
                TickFrequency = 2,
                IsSnapToTickEnabled = true,
                IsEnabled = false,
                VerticalAlignment = VerticalAlignment.Center
            };
            slider.ValueChanged += OnMarginSliderChanged;
            Grid.SetColumn(slider, 1);
            row.Children.Add(slider);
            return row;
        }

        private void OnMarginSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_isUpdatingUi || _video == null) return;
            if (_rbCropManual != null)
            {
                bool prev = _isUpdatingUi;
                _isUpdatingUi = true;
                _rbCropManual.IsChecked = true;
                _isUpdatingUi = prev;
            }

            int top = ((int)Math.Round(_slTopBar.Value)) & ~1;
            int bottom = ((int)Math.Round(_slBottomBar.Value)) & ~1;
            int left = ParseNonNegInt(_tbLeftBar.Text) & ~1;
            int right = ParseNonNegInt(_tbRightBar.Text) & ~1;
            ApplyMarginsImmediate(top, bottom, left, right, "Manual free-crop slider");
        }

        private void SyncCropInputsFromBox()
        {
            if (_cropBox == null) return;
            bool prev = _isUpdatingUi;
            _isUpdatingUi = true;
            try
            {
                _tbTopBar.Text = _cropBox.TopBar.ToString(CultureInfo.InvariantCulture);
                _tbBottomBar.Text = _cropBox.BottomBar.ToString(CultureInfo.InvariantCulture);
                _tbLeftBar.Text = _cropBox.LeftBar.ToString(CultureInfo.InvariantCulture);
                _tbRightBar.Text = _cropBox.RightBar.ToString(CultureInfo.InvariantCulture);
                if (_slTopBar != null) _slTopBar.Value = Math.Min(_slTopBar.Maximum, _cropBox.TopBar);
                if (_slBottomBar != null) _slBottomBar.Value = Math.Min(_slBottomBar.Maximum, _cropBox.BottomBar);
            }
            finally
            {
                _isUpdatingUi = prev;
            }
        }

        private void ApplyMarginsImmediate(int top, int bottom, int left, int right, string originLabel)
        {
            if (_video == null) return;
            left = Math.Max(0, Math.Min(left, _video.Width - 64)) & ~1;
            right = Math.Max(0, Math.Min(right, _video.Width - 64 - left)) & ~1;
            top = Math.Max(0, Math.Min(top, _video.Height - 64)) & ~1;
            bottom = Math.Max(0, Math.Min(bottom, _video.Height - 64 - top)) & ~1;

            int w = (_video.Width - left - right) & ~1;
            int h = (_video.Height - top - bottom) & ~1;
            if (w < 64 || h < 64) return;

            _cropBox = new CropBox
            {
                SourceWidth = _video.Width,
                SourceHeight = _video.Height,
                X = left,
                Y = top,
                Width = w,
                Height = h
            };
            _cropBox.Diagnostics = string.Format(
                CultureInfo.InvariantCulture,
                "{0}: crop={1}:{2}:{3}:{4} ({5}) — T:{6}px B:{7}px L:{8}px R:{9}px.",
                originLabel, _cropBox.Width, _cropBox.Height, _cropBox.X, _cropBox.Y,
                _cropBox.AspectRatioLabel, _cropBox.TopBar, _cropBox.BottomBar, _cropBox.LeftBar, _cropBox.RightBar);
            SyncCropInputsFromBox();
            _lblDetectSummary.Text = _cropBox.Diagnostics;
            _lblDetectSummary.Foreground = _cropBox.HasBarsToRemove ? Theme.CyanBrush : Theme.MutedBrush;
            UpdateResolutionAndBitrateUi();
            RedrawCropOverlay();
        }

        private async Task ApplyManualMarginsAsync()
        {
            if (_video == null) return;
            int top = ParseNonNegInt(_tbTopBar.Text) & ~1;
            int bottom = ParseNonNegInt(_tbBottomBar.Text) & ~1;
            int left = ParseNonNegInt(_tbLeftBar.Text) & ~1;
            int right = ParseNonNegInt(_tbRightBar.Text) & ~1;

            int w = (_video.Width - left - right) & ~1;
            int h = (_video.Height - top - bottom) & ~1;
            if (w < 64 || h < 64)
            {
                MessageBox.Show(this, "Cropped dimensions are too small (minimum 64×64).", "Invalid Crop", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (_rbCropManual != null)
            {
                _isUpdatingUi = true;
                _rbCropManual.IsChecked = true;
                _isUpdatingUi = false;
            }
            ApplyMarginsImmediate(top, bottom, left, right, "Manual free crop set");
            await RefreshPreviewAsync();
        }

        private async Task ResetCropMarginsAsync()
        {
            if (_video == null) return;
            _cropBox = new CropBox
            {
                SourceWidth = _video.Width,
                SourceHeight = _video.Height,
                X = 0,
                Y = 0,
                Width = _video.Width & ~1,
                Height = _video.Height & ~1,
                Diagnostics = "Reset to full video frame (no cropping)."
            };
            SyncCropInputsFromBox();
            _lblDetectSummary.Text = _cropBox.Diagnostics;
            _lblDetectSummary.Foreground = Theme.MutedBrush;
            UpdateResolutionAndBitrateUi();
            await RefreshPreviewAsync();
            RedrawCropOverlay();
        }

        private async Task RefreshPreviewAsync()
        {
            if (_video == null || _ffmpeg == null || !_ffmpeg.IsValid) return;

            if (_previewCts != null) _previewCts.Cancel();
            _previewCts = new CancellationTokenSource();
            CancellationToken ct = _previewCts.Token;

            try
            {
                bool previewCropped = _chkPreviewCropped.IsChecked == true && _cropBox != null;
                string jpgPath = System.IO.Path.Combine(_tempPreviewDir,
                    string.Format(CultureInfo.InvariantCulture, "preview_{0}.jpg", Guid.NewGuid().ToString("N")));

                string created = await VideoProcessor.ExtractPreviewFrameAsync(
                    _ffmpeg, _video.FilePath, _currentPreviewSeconds, jpgPath,
                    previewCropped ? _cropBox : null, ct);

                if (ct.IsCancellationRequested || string.IsNullOrEmpty(created)) return;

                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.UriSource = new Uri(created);
                bmp.EndInit();
                bmp.Freeze();

                _imgPreview.Source = bmp;
                _lblPreviewOverlay.Visibility = Visibility.Collapsed;
                try { File.Delete(created); } catch { }

                RedrawCropOverlay();
            }
            catch (OperationCanceledException) { }
            catch { }
        }

        private bool IsInteractiveCropActive()
        {
            return _video != null && _cropBox != null && _imgPreview.Source != null &&
                   _activeTabIndex == 0 && _chkPreviewCropped.IsChecked != true && !_isBusy;
        }

        private bool GetPreviewImageRect(out Point offset, out double ctrlW, out double ctrlH)
        {
            offset = new Point(0, 0);
            ctrlW = _imgPreview.ActualWidth;
            ctrlH = _imgPreview.ActualHeight;
            if (_video == null || _imgPreview.Source == null || ctrlW <= 2 || ctrlH <= 2) return false;
            offset = _imgPreview.TranslatePoint(new Point(0, 0), _previewHost);
            return true;
        }

        private CropDragMode HitTestCropOverlay(Point pt, Point offset, double ctrlW, double ctrlH)
        {
            double scaleX = ctrlW / _video.Width;
            double scaleY = ctrlH / _video.Height;
            double cx = offset.X + _cropBox.X * scaleX;
            double cy = offset.Y + _cropBox.Y * scaleY;
            double cw = _cropBox.Width * scaleX;
            double ch = _cropBox.Height * scaleY;
            double right = cx + cw;
            double bottom = cy + ch;

            const double tol = 11.0;
            bool inX = pt.X >= cx - tol && pt.X <= right + tol;
            bool inY = pt.Y >= cy - tol && pt.Y <= bottom + tol;

            if (inX && Math.Abs(pt.Y - cy) <= tol) return CropDragMode.TopEdge;
            if (inX && Math.Abs(pt.Y - bottom) <= tol) return CropDragMode.BottomEdge;
            if (inY && Math.Abs(pt.X - cx) <= tol) return CropDragMode.LeftEdge;
            if (inY && Math.Abs(pt.X - right) <= tol) return CropDragMode.RightEdge;
            if (_cropBox.HasBarsToRemove && pt.X > cx && pt.X < right && pt.Y > cy && pt.Y < bottom)
                return CropDragMode.MoveBox;
            if (pt.X >= offset.X && pt.X <= offset.X + ctrlW && pt.Y >= offset.Y && pt.Y <= offset.Y + ctrlH)
                return CropDragMode.NewRect;
            return CropDragMode.None;
        }

        private static Cursor CursorForDragMode(CropDragMode mode)
        {
            switch (mode)
            {
                case CropDragMode.TopEdge:
                case CropDragMode.BottomEdge:
                    return Cursors.SizeNS;
                case CropDragMode.LeftEdge:
                case CropDragMode.RightEdge:
                    return Cursors.SizeWE;
                case CropDragMode.MoveBox:
                    return Cursors.SizeAll;
                case CropDragMode.NewRect:
                    return Cursors.Cross;
                default:
                    return Cursors.Arrow;
            }
        }

        private void OnPreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (!IsInteractiveCropActive()) return;
            Point offset;
            double ctrlW, ctrlH;
            if (!GetPreviewImageRect(out offset, out ctrlW, out ctrlH)) return;

            Point pt = e.GetPosition(_cropOverlayCanvas);
            CropDragMode mode = HitTestCropOverlay(pt, offset, ctrlW, ctrlH);
            if (mode == CropDragMode.None) return;

            _dragMode = mode;
            _dragStartCanvas = pt;
            _dragMoved = false;
            _dragStartCrop = new CropBox
            {
                SourceWidth = _cropBox.SourceWidth,
                SourceHeight = _cropBox.SourceHeight,
                X = _cropBox.X,
                Y = _cropBox.Y,
                Width = _cropBox.Width,
                Height = _cropBox.Height
            };

            if (_rbCropManual != null)
            {
                bool prev = _isUpdatingUi;
                _isUpdatingUi = true;
                _rbCropManual.IsChecked = true;
                _isUpdatingUi = prev;
            }

            _cropOverlayCanvas.Cursor = CursorForDragMode(mode);
            _cropOverlayCanvas.CaptureMouse();
            e.Handled = true;
        }

        private void OnPreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (!IsInteractiveCropActive())
            {
                _cropOverlayCanvas.Cursor = Cursors.Arrow;
                return;
            }

            Point offset;
            double ctrlW, ctrlH;
            if (!GetPreviewImageRect(out offset, out ctrlW, out ctrlH)) return;

            Point pt = e.GetPosition(_cropOverlayCanvas);
            if (_dragMode == CropDragMode.None)
            {
                _cropOverlayCanvas.Cursor = CursorForDragMode(HitTestCropOverlay(pt, offset, ctrlW, ctrlH));
                return;
            }

            if (Math.Abs(pt.X - _dragStartCanvas.X) >= 3 || Math.Abs(pt.Y - _dragStartCanvas.Y) >= 3)
                _dragMoved = true;
            if (!_dragMoved) return;

            double scaleX = ctrlW / _video.Width;
            double scaleY = ctrlH / _video.Height;
            int dx = ((int)Math.Round((pt.X - _dragStartCanvas.X) / scaleX)) & ~1;
            int dy = ((int)Math.Round((pt.Y - _dragStartCanvas.Y) / scaleY)) & ~1;

            int sLeft = _dragStartCrop.LeftBar;
            int sRight = _dragStartCrop.RightBar;
            int sTop = _dragStartCrop.TopBar;
            int sBottom = _dragStartCrop.BottomBar;

            switch (_dragMode)
            {
                case CropDragMode.TopEdge:
                    ApplyMarginsImmediate(Math.Max(0, sTop + dy), sBottom, sLeft, sRight, "Free crop drag");
                    break;
                case CropDragMode.BottomEdge:
                    ApplyMarginsImmediate(sTop, Math.Max(0, sBottom - dy), sLeft, sRight, "Free crop drag");
                    break;
                case CropDragMode.LeftEdge:
                    ApplyMarginsImmediate(sTop, sBottom, Math.Max(0, sLeft + dx), sRight, "Free crop drag");
                    break;
                case CropDragMode.RightEdge:
                    ApplyMarginsImmediate(sTop, sBottom, sLeft, Math.Max(0, sRight - dx), "Free crop drag");
                    break;
                case CropDragMode.MoveBox:
                    int newX = Math.Max(0, Math.Min(sLeft + dx, _video.Width - _dragStartCrop.Width)) & ~1;
                    int newY = Math.Max(0, Math.Min(sTop + dy, _video.Height - _dragStartCrop.Height)) & ~1;
                    int newRight = _video.Width - newX - _dragStartCrop.Width;
                    int newBottom = _video.Height - newY - _dragStartCrop.Height;
                    ApplyMarginsImmediate(newY, newBottom, newX, newRight, "Free crop move");
                    break;
                case CropDragMode.NewRect:
                    int x1 = ((int)Math.Round((Math.Min(_dragStartCanvas.X, pt.X) - offset.X) / scaleX)) & ~1;
                    int x2 = ((int)Math.Round((Math.Max(_dragStartCanvas.X, pt.X) - offset.X) / scaleX)) & ~1;
                    int y1 = ((int)Math.Round((Math.Min(_dragStartCanvas.Y, pt.Y) - offset.Y) / scaleY)) & ~1;
                    int y2 = ((int)Math.Round((Math.Max(_dragStartCanvas.Y, pt.Y) - offset.Y) / scaleY)) & ~1;
                    x1 = Math.Max(0, Math.Min(x1, _video.Width - 64));
                    x2 = Math.Max(x1 + 64, Math.Min(x2, _video.Width));
                    y1 = Math.Max(0, Math.Min(y1, _video.Height - 64));
                    y2 = Math.Max(y1 + 64, Math.Min(y2, _video.Height));
                    ApplyMarginsImmediate(y1, _video.Height - y2, x1, _video.Width - x2, "Free crop drag");
                    break;
            }
        }

        private void OnPreviewMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (_dragMode == CropDragMode.None) return;
            _dragMode = CropDragMode.None;
            if (_cropOverlayCanvas.IsMouseCaptured) _cropOverlayCanvas.ReleaseMouseCapture();
            RedrawCropOverlay();
            e.Handled = true;
        }

        private void RedrawCropOverlay()
        {
            _cropOverlayCanvas.Children.Clear();
            if (_video == null || _cropBox == null || _imgPreview.Source == null) return;
            if (_activeTabIndex != 0 || _chkPreviewCropped.IsChecked == true) return;
            // Always show the selection box, handles, and badge in both Auto and Manual modes.

            Point offset;
            double ctrlW, ctrlH;
            if (!GetPreviewImageRect(out offset, out ctrlW, out ctrlH)) return;

            double scaleX = ctrlW / _video.Width;
            double scaleY = ctrlH / _video.Height;

            double cx = offset.X + _cropBox.X * scaleX;
            double cy = offset.Y + _cropBox.Y * scaleY;
            double cw = _cropBox.Width * scaleX;
            double ch = _cropBox.Height * scaleY;

            if (cy > offset.Y) AddMaskRect(offset.X, offset.Y, ctrlW, cy - offset.Y);
            double bottomY = cy + ch;
            double imgBottom = offset.Y + ctrlH;
            if (imgBottom > bottomY) AddMaskRect(offset.X, bottomY, ctrlW, imgBottom - bottomY);
            if (cx > offset.X) AddMaskRect(offset.X, cy, cx - offset.X, ch);
            double rightX = cx + cw;
            double imgRight = offset.X + ctrlW;
            if (imgRight > rightX) AddMaskRect(rightX, cy, imgRight - rightX, ch);

            var outline = new Rectangle
            {
                Width = Math.Max(1, cw),
                Height = Math.Max(1, ch),
                Stroke = Theme.CyanBrush,
                StrokeThickness = 2
            };
            Canvas.SetLeft(outline, cx);
            Canvas.SetTop(outline, cy);
            _cropOverlayCanvas.Children.Add(outline);

            // Edge drag handles (top, bottom, left, right midpoints)
            AddDragHandle(cx + cw * 0.5, cy, true);
            AddDragHandle(cx + cw * 0.5, cy + ch, true);
            AddDragHandle(cx, cy + ch * 0.5, false);
            AddDragHandle(cx + cw, cy + ch * 0.5, false);

            string badgeText = _cropBox.HasBarsToRemove
                ? string.Format(CultureInfo.InvariantCulture, "Crop {0}×{1} ({2})  T:{3} B:{4} L:{5} R:{6}",
                    _cropBox.Width, _cropBox.Height, _cropBox.AspectRatioLabel,
                    _cropBox.TopBar, _cropBox.BottomBar, _cropBox.LeftBar, _cropBox.RightBar)
                : string.Format(CultureInfo.InvariantCulture, "Active {0}×{1} ({2})  T:0 B:0 L:0 R:0",
                    _cropBox.Width, _cropBox.Height, _cropBox.AspectRatioLabel);
            var badge = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(200, 14, 18, 28)),
                BorderBrush = Theme.CyanBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(7, 2, 7, 2),
                IsHitTestVisible = false,
                Child = new TextBlock
                {
                    Text = badgeText,
                    Foreground = Theme.CyanBrush,
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold
                }
            };
            Canvas.SetLeft(badge, cx + 6);
            Canvas.SetTop(badge, Math.Max(offset.Y + 4, cy + 6));
            _cropOverlayCanvas.Children.Add(badge);
        }

        private void AddDragHandle(double centerX, double centerY, bool horizontalBar)
        {
            double w = horizontalBar ? 34 : 7;
            double h = horizontalBar ? 7 : 34;
            var handle = new Rectangle
            {
                Width = w,
                Height = h,
                RadiusX = 3,
                RadiusY = 3,
                Fill = Theme.CyanBrush,
                Stroke = Brushes.Black,
                StrokeThickness = 1,
                IsHitTestVisible = false
            };
            Canvas.SetLeft(handle, centerX - w * 0.5);
            Canvas.SetTop(handle, centerY - h * 0.5);
            _cropOverlayCanvas.Children.Add(handle);
        }

        private void AddMaskRect(double x, double y, double w, double h)
        {
            if (w <= 0 || h <= 0) return;
            var r = new Rectangle { Width = w, Height = h, Fill = Theme.MaskBrush, IsHitTestVisible = false };
            Canvas.SetLeft(r, x);
            Canvas.SetTop(r, y);
            _cropOverlayCanvas.Children.Add(r);
        }

        private async Task RunCropAsync()
        {
            if (_video == null || _cropBox == null)
            {
                MessageBox.Show(this, "Please load a video first.", "No Video", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            // Read exact margin inputs without overwriting the selected auto/manual radio mode
            int mTop = ParseNonNegInt(_tbTopBar.Text) & ~1;
            int mBottom = ParseNonNegInt(_tbBottomBar.Text) & ~1;
            int mLeft = ParseNonNegInt(_tbLeftBar.Text) & ~1;
            int mRight = ParseNonNegInt(_tbRightBar.Text) & ~1;
            int mW = (_video.Width - mLeft - mRight) & ~1;
            int mH = (_video.Height - mTop - mBottom) & ~1;
            if (mW < 64 || mH < 64)
            {
                MessageBox.Show(this, "Cropped dimensions are too small (minimum 64×64).", "Invalid Crop", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            bool isManualMode = _rbCropManual != null && _rbCropManual.IsChecked == true;
            ApplyMarginsImmediate(mTop, mBottom, mLeft, mRight,
                isManualMode ? "Manual free crop" : "Auto crop");

            // Automatically detect & remove any remaining encoded black bars inside the user's manual selection
            // (keeps exact free-form aspect ratio, zero stretching, never expands outside selection).
            if (isManualMode && _ffmpeg != null && _ffmpeg.IsValid)
            {
                _jobCts = new CancellationTokenSource();
                SetBusy(true, "Checking for black bars inside manual selection...");
                try
                {
                    var scanStatus = new Progress<string>(msg => _lblProgressStatus.Text = msg);
                    CropBox tightened = await BlackBarDetector.TightenBarsInsideBoxAsync(_ffmpeg, _video, _cropBox, scanStatus, _jobCts.Token);
                    if (tightened != null)
                    {
                        _cropBox = tightened;
                        _isUpdatingUi = true;
                        SyncCropInputsFromBox();
                        _isUpdatingUi = false;
                        _lblDetectSummary.Text = _cropBox.Diagnostics;
                        _lblDetectSummary.Foreground = Theme.CyanBrush;
                        UpdateResolutionAndBitrateUi();
                        RedrawCropOverlay();
                    }
                }
                catch (OperationCanceledException)
                {
                    SetBusy(false, "Cropping cancelled.");
                    return;
                }
                catch
                {
                    // Fall back to user's manual selection if scan fails
                }
                finally
                {
                    SetBusy(false, "Ready to crop.");
                }
            }

            var trim = new TrimRange { Enabled = _chkCropInlineTrim.IsChecked == true };
            if (trim.Enabled)
            {
                double st, en;
                if (!VideoInfo.TryParseTimestamp(_tbCropTrimStart.Text, out st) ||
                    !VideoInfo.TryParseTimestamp(_tbCropTrimEnd.Text, out en) || en <= st)
                {
                    MessageBox.Show(this, "Please enter valid Start and End timestamps (End > Start).", "Invalid Trim Range", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                trim.StartSeconds = st;
                trim.EndSeconds = en;
            }

            string requestedOut = _tbCropOutput.Text.Trim();
            if (string.IsNullOrEmpty(requestedOut)) requestedOut = SuggestSuffixPath(_video.FilePath, "_cropped", ".mkv");
            string finalOut = VideoProcessor.EnsureOutputPath(requestedOut, _chkCropOverwrite.IsChecked == true);
            string tempOut = VideoProcessor.BuildTempPath(finalOut);

            // Keep the exact active/manual area (no forced side-crop!).
            // When "Fill screen on playback" is checked, set display aspect to fill screen with zero black bars.
            bool singlePassSmart = _cbCropMode.SelectedIndex == 0;
            bool trueLossless = _cbCropMode.SelectedIndex == 2;
            OutputResolutionPreset outRes = GetSelectedResolution(_cbCropResolution);
            bool fillPlayback = _chkCropFillPlayback != null && _chkCropFillPlayback.IsChecked == true;
            bool force16x9 = fillPlayback || _cropBox.IsApproximately16x9;
            bool allowUpscale = force16x9 && outRes != OutputResolutionPreset.Auto;
            var opts = new CropJobOptions
            {
                Source = _video,
                Crop = _cropBox,
                Trim = trim,
                Encoder = GetSelectedEncoder(_cbCropEncoder),
                OutputResolution = outRes,
                ForceFullScreen16x9 = force16x9,
                AllowUpscale = allowUpscale,
                TrueLossless = trueLossless,
                QualityCq = 0,
                SinglePassCompress = singlePassSmart,
                TargetBitrateMbps = 0,
                VerifyQuality = _chkCropVerifyQuality.IsChecked == true,
                OutputPath = finalOut,
                Overwrite = _chkCropOverwrite.IsChecked == true
            };

            string args = VideoProcessor.BuildCropArgs(opts, _caps, tempOut);
            double expectedDur = trim.Enabled ? trim.ClampedDuration(_video.DurationSeconds) : _video.DurationSeconds;

            _jobCts = new CancellationTokenSource();
            SetBusy(true, trueLossless
                ? "Cropping video (true lossless PSNR: ∞)..."
                : (force16x9
                    ? "Cropping video to full-screen (no black bars)..."
                    : "Cropping video (free crop)..."));

            var prog = new Progress<JobProgress>(p =>
            {
                _progressBar.Value = p.Fraction * 100.0;
                _lblProgressStatus.Text = p.StatusText;
            });

            JobResult res = await VideoProcessor.RunFfmpegJobAsync(_ffmpeg, args, tempOut, finalOut, expectedDur, prog, _jobCts.Token);

            int outW, outH;
            bool scaled = force16x9
                ? VideoProcessor.ResolveFill16x9Dimensions(_cropBox.Width, _cropBox.Height, outRes, out outW, out outH)
                : VideoProcessor.ResolveOutputDimensions(_cropBox.Width, _cropBox.Height, outRes, out outW, out outH, allowUpscale);
            if (res.Success && opts.VerifyQuality && !trim.Enabled && !scaled)
            {
                _lblProgressStatus.Text = "Verifying PSNR / SSIM quality score (0–3s check)...";
                res.SsimSummary = await VideoProcessor.VerifyQualityAsync(_ffmpeg, res.OutputPath, _video.FilePath, _cropBox, 0, CancellationToken.None);
            }

            SetBusy(false, res.Success ? "Cropping completed!" : (res.Cancelled ? "Cropping cancelled." : "Cropping failed."));

            if (!res.Success)
            {
                if (!res.Cancelled)
                    MessageBox.Show(this, "Cropping failed:\n\n" + res.ErrorMessage, "Crop Error", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            _lastOutputPath = res.OutputPath;
            _btnOpenFolder.IsEnabled = true;
            _btnPlayOutput.IsEnabled = true;

            // Prompt user if they would like to compress the cropped video further in the next step
            PostCropAction next = Dialogs.ShowPostCropCompressPrompt(this, res, _cropBox);
            if (next != PostCropAction.Done)
            {
                await LoadVideoIntoCompressTabAsync(res.OutputPath);
                if (next == PostCropAction.CompressLosslessNow)
                {
                    _cbCompressPreset.SelectedIndex = 4;
                    await RunCompressAsync();
                }
                else if (next == PostCropAction.CompressVbrNow)
                {
                    _cbCompressPreset.SelectedIndex = 0;
                    await RunCompressAsync();
                }
            }
        }

        private async Task LoadVideoIntoCompressTabAsync(string videoPath)
        {
            _video = await VideoProcessor.ProbeVideoAsync(_ffmpeg, videoPath, CancellationToken.None);
            ApplyLoadedVideoToUi();
            SwitchTab(1);
            await RefreshPreviewAsync();
        }

        private async Task RunCompressAsync()
        {
            if (_video == null)
            {
                MessageBox.Show(this, "Please load a video first.", "No Video", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            bool trueLossless = _cbCompressPreset.SelectedIndex == 4;
            OutputResolutionPreset outRes = GetSelectedResolution(_cbCompressResolution);
            int outW, outH;
            bool scaled = VideoProcessor.ResolveOutputDimensions(_video.Width, _video.Height, outRes, out outW, out outH);

            double targetMbps = 0, maxMbps = 0, bufMbps = 0;
            if (!trueLossless)
            {
                if (_cbCompressPreset.SelectedIndex <= 1)
                {
                    targetMbps = VideoProcessor.ComputeSmartTargetBitrateMbps(_video, outW, outH, compressSmaller: _cbCompressPreset.SelectedIndex == 0);
                    maxMbps = Math.Round(targetMbps * 1.5, 1);
                    bufMbps = Math.Round(targetMbps * 2.0, 1);
                }
                else if (!double.TryParse(_tbTargetMbps.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out targetMbps) || targetMbps <= 0.1 ||
                    !double.TryParse(_tbMaxMbps.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out maxMbps) || maxMbps <= 0.1 ||
                    !double.TryParse(_tbBufferMbps.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out bufMbps) || bufMbps <= 0.1)
                {
                    MessageBox.Show(this, "Enter valid positive bitrate values in Mbps.", "Invalid Bitrate", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
            }

            string requestedOut = _tbCompressOutput.Text.Trim();
            if (string.IsNullOrEmpty(requestedOut)) requestedOut = SuggestSuffixPath(_video.FilePath, "_compressed", ".mkv");
            string finalOut = VideoProcessor.EnsureOutputPath(requestedOut, _chkCompressOverwrite.IsChecked == true);
            string tempOut = VideoProcessor.BuildTempPath(finalOut);

            var opts = new CompressJobOptions
            {
                Source = _video,
                Encoder = GetSelectedEncoder(_cbCompressEncoder),
                OutputResolution = outRes,
                TrueLossless = trueLossless,
                TargetBitrateMbps = targetMbps,
                MaxBitrateMbps = maxMbps,
                BufferSizeMbps = bufMbps,
                MultipassFullres = _chkMultipass.IsChecked == true,
                SpatialAq = _chkSpatialAq.IsChecked == true,
                VerifySsim = _chkVerifySsim.IsChecked == true,
                OutputPath = finalOut,
                Overwrite = _chkCompressOverwrite.IsChecked == true
            };

            string args = VideoProcessor.BuildCompressArgs(opts, _caps, tempOut);
            _jobCts = new CancellationTokenSource();
            SetBusy(true, trueLossless
                ? "Compressing video (true lossless PSNR: ∞)..."
                : string.Format(CultureInfo.InvariantCulture, "Compressing video ({0}×{1}, ~{2:0.0} Mbps)...", outW, outH, targetMbps));

            var prog = new Progress<JobProgress>(p =>
            {
                _progressBar.Value = p.Fraction * 100.0;
                _lblProgressStatus.Text = p.StatusText;
            });

            JobResult res = await VideoProcessor.RunFfmpegJobAsync(_ffmpeg, args, tempOut, finalOut, _video.DurationSeconds, prog, _jobCts.Token);

            if (res.Success && opts.VerifySsim && !scaled)
            {
                _lblProgressStatus.Text = "Verifying PSNR / SSIM quality score (0–3s check)...";
                res.SsimSummary = await VideoProcessor.VerifyQualityAsync(_ffmpeg, res.OutputPath, _video.FilePath, null, 0, CancellationToken.None);
            }

            SetBusy(false, res.Success ? "Compression completed!" : (res.Cancelled ? "Compression cancelled." : "Compression failed."));

            if (!res.Success)
            {
                if (!res.Cancelled)
                    MessageBox.Show(this, "Compression failed:\n\n" + res.ErrorMessage, "Compression Error", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            _lastOutputPath = res.OutputPath;
            _btnOpenFolder.IsEnabled = true;
            _btnPlayOutput.IsEnabled = true;

            long outBytes = res.OutputInfo != null ? res.OutputInfo.FileSizeBytes : new FileInfo(res.OutputPath).Length;
            double deltaPct = _video.FileSizeBytes > 0 ? ((outBytes - _video.FileSizeBytes) * 100.0 / _video.FileSizeBytes) : 0;
            string ssimLine = !string.IsNullOrEmpty(res.SsimSummary) ? ("\n" + res.SsimSummary) : "";

            _lblCompressResultInfo.Text = string.Format(
                CultureInfo.InvariantCulture,
                "Saved: {0}\nSize: {1} → {2} ({3:+0.0;-0.0;0.0}% change)  •  Time: {4:mm\\:ss}{5}",
                res.OutputPath,
                VideoInfo.FormatBytes(_video.FileSizeBytes),
                VideoInfo.FormatBytes(outBytes),
                deltaPct,
                res.Elapsed,
                ssimLine);
        }

        private async Task RunTrimAsync()
        {
            if (_video == null)
            {
                MessageBox.Show(this, "Please load a video first.", "No Video", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            double st, en;
            if (!VideoInfo.TryParseTimestamp(_tbTrimStart.Text, out st) ||
                !VideoInfo.TryParseTimestamp(_tbTrimEnd.Text, out en) || en <= st)
            {
                MessageBox.Show(this, "Please enter valid Start and End timestamps (End > Start).", "Invalid Trim Range", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string requestedOut = _tbTrimOutput.Text.Trim();
            if (string.IsNullOrEmpty(requestedOut)) requestedOut = SuggestSuffixPath(_video.FilePath, "_trimmed", null);
            string finalOut = VideoProcessor.EnsureOutputPath(requestedOut, _chkTrimOverwrite.IsChecked == true);
            string tempOut = VideoProcessor.BuildTempPath(finalOut);

            OutputResolutionPreset outRes = GetSelectedResolution(_cbTrimResolution);
            bool streamCopy = _rbTrimStreamCopy.IsChecked == true && outRes == OutputResolutionPreset.Auto;
            bool trueLossless = _rbTrimExactLossless.IsChecked == true;

            var trim = new TrimRange
            {
                Enabled = true,
                StartSeconds = st,
                EndSeconds = en,
                StreamCopy = streamCopy
            };

            var opts = new TrimJobOptions
            {
                Source = _video,
                Trim = trim,
                Encoder = GetSelectedEncoder(_cbTrimEncoder),
                OutputResolution = outRes,
                TrueLossless = trueLossless,
                QualityCq = 0,
                OutputPath = finalOut,
                Overwrite = _chkTrimOverwrite.IsChecked == true
            };

            string args = VideoProcessor.BuildTrimArgs(opts, _caps, tempOut);
            double expectedDur = trim.ClampedDuration(_video.DurationSeconds);

            _jobCts = new CancellationTokenSource();
            SetBusy(true, streamCopy
                ? "Trimming video (lossless stream copy)..."
                : (trueLossless ? "Trimming video (frame-exact lossless PSNR: ∞)..." : "Trimming video (frame-exact compact)..."));

            var prog = new Progress<JobProgress>(p =>
            {
                _progressBar.Value = p.Fraction * 100.0;
                _lblProgressStatus.Text = p.StatusText;
            });

            JobResult res = await VideoProcessor.RunFfmpegJobAsync(_ffmpeg, args, tempOut, finalOut, expectedDur, prog, _jobCts.Token);
            SetBusy(false, res.Success ? "Trim completed!" : (res.Cancelled ? "Trim cancelled." : "Trim failed."));

            if (!res.Success)
            {
                if (!res.Cancelled)
                    MessageBox.Show(this, "Trim failed:\n\n" + res.ErrorMessage, "Trim Error", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            _lastOutputPath = res.OutputPath;
            _btnOpenFolder.IsEnabled = true;
            _btnPlayOutput.IsEnabled = true;

            MessageBox.Show(this,
                string.Format(CultureInfo.InvariantCulture, "Video trimmed successfully!\n\nSaved to:\n{0}\nDuration: {1}  •  Size: {2}",
                    res.OutputPath,
                    res.OutputInfo != null ? VideoInfo.FormatTimestamp(res.OutputInfo.DurationSeconds) : "",
                    res.OutputInfo != null ? VideoInfo.FormatBytes(res.OutputInfo.FileSizeBytes) : ""),
                "Trim Complete", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void UpdateTrimDurationLabel()
        {
            if (_lblTrimDuration == null) return;
            double st, en;
            if (VideoInfo.TryParseTimestamp(_tbTrimStart.Text, out st) &&
                VideoInfo.TryParseTimestamp(_tbTrimEnd.Text, out en) && en >= st)
            {
                _lblTrimDuration.Text = "Selected clip: " + VideoInfo.FormatTimestamp(en - st);
                _lblTrimDuration.Foreground = Theme.CyanBrush;
            }
            else
            {
                _lblTrimDuration.Text = "Invalid start/end timestamp";
                _lblTrimDuration.Foreground = Theme.WarningBrush;
            }
        }

        private void JumpFraction(double fraction)
        {
            if (_video == null) return;
            JumpSeconds(_video.DurationSeconds * fraction);
        }

        private void JumpSeconds(double seconds)
        {
            if (_video == null) return;
            double clamped = Math.Max(0, Math.Min(_video.DurationSeconds - 0.1, seconds));
            _scrubSlider.Value = clamped;
        }

        private void SetBusy(bool busy, string statusText)
        {
            _isBusy = busy;
            _tbSourcePath.IsReadOnly = busy;
            _btnBrowse.IsEnabled = !busy;
            if (_rbCropAuto16x9 != null) _rbCropAuto16x9.IsEnabled = !busy;
            _rbCropManual.IsEnabled = !busy;
            _slTopBar.IsEnabled = !busy && _video != null;
            _slBottomBar.IsEnabled = !busy && _video != null;
            _btnRedetect.IsEnabled = !busy;
            if (_cbCropResolution != null) _cbCropResolution.IsEnabled = !busy;
            if (_cbCompressResolution != null) _cbCompressResolution.IsEnabled = !busy;
            if (_cbTrimResolution != null) _cbTrimResolution.IsEnabled = !busy;
            _btnRunCrop.IsEnabled = !busy;
            _btnRunCompress.IsEnabled = !busy;
            _btnRunTrim.IsEnabled = !busy;
            if (_btnRunJoin != null) _btnRunJoin.IsEnabled = !busy;
            if (_btnJoinAdd != null) _btnJoinAdd.IsEnabled = !busy;
            if (_btnJoinAddCurrent != null) _btnJoinAddCurrent.IsEnabled = !busy;
            if (_btnJoinUp != null) _btnJoinUp.IsEnabled = !busy;
            if (_btnJoinDown != null) _btnJoinDown.IsEnabled = !busy;
            if (_btnJoinRemove != null) _btnJoinRemove.IsEnabled = !busy;
            if (_btnJoinClear != null) _btnJoinClear.IsEnabled = !busy;
            _btnCancel.IsEnabled = busy;
            if (!busy && _progressBar.Value > 0 && statusText.Contains("completed"))
                _progressBar.Value = 100;
            else if (busy)
                _progressBar.Value = 0;

            _lblProgressStatus.Text = statusText;
        }

        private void OpenLastOutputFolder()
        {
            if (string.IsNullOrEmpty(_lastOutputPath) || !File.Exists(_lastOutputPath)) return;
            Process.Start("explorer.exe", "/select,\"" + _lastOutputPath + "\"");
        }

        private void PlayLastOutput()
        {
            if (string.IsNullOrEmpty(_lastOutputPath) || !File.Exists(_lastOutputPath)) return;
            Process.Start(new ProcessStartInfo { FileName = _lastOutputPath, UseShellExecute = true });
        }

        private void CleanupTempPreviews()
        {
            try { if (Directory.Exists(_tempPreviewDir)) Directory.Delete(_tempPreviewDir, true); } catch { }
        }

        private static string SuggestSuffixPath(string inputPath, string suffix, string overrideExt = null)
        {
            string dir = System.IO.Path.GetDirectoryName(inputPath) ?? ".";
            string name = System.IO.Path.GetFileNameWithoutExtension(inputPath);
            string ext = !string.IsNullOrEmpty(overrideExt) ? overrideExt : System.IO.Path.GetExtension(inputPath);
            if (string.IsNullOrEmpty(ext)) ext = ".mkv";
            return System.IO.Path.Combine(dir, name + suffix + ext);
        }

        private static int ParseNonNegInt(string text)
        {
            int v;
            return int.TryParse((text ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out v) && v >= 0 ? v : 0;
        }
    }
}
