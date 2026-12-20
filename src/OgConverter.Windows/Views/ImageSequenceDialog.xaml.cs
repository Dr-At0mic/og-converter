using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OgConverter.Models;
using OgConverter.Services;

namespace OgConverter.Views
{
    /// <summary>
    /// Picks the format, bit depth, frame range, size, rate and folder for exporting a video's frames as numbered
    /// PNG or OpenEXR images (Image Sequence).
    /// </summary>
    public partial class ImageSequenceDialog : Window
    {
        private readonly string _path;
        private readonly AppSettings _settings;
        private readonly string? _ffmpeg;

        private bool _building = true;
        private bool _folderEdited;
        private bool _widthEdited, _heightEdited;
        private bool _probing;
        private string? _loadError;
        private string? _loadNote;
        private double _sourceFps;
        private int _sourceWidth, _sourceHeight;
        private ImageSequenceFormat _format = ImageSequenceFormat.Png;
        private int _pngBitDepth = 8;

        public ToolParameters? Result { get; private set; }

        public ImageSequenceDialog(string path, AppSettings settings, string? ffmpeg)
        {
            InitializeComponent();
            _path = path;
            _settings = settings;
            _ffmpeg = ffmpeg;
            _probing = ffmpeg != null;
            FileInfoText.Text = Path.GetFileName(path);
            FileInfoText.ToolTip = path;

            if (ffmpeg == null)
            {
                _loadError = "Exporting an image sequence needs FFmpeg, which wasn't found.";
                MissingText.Text = "Image Sequence needs FFmpeg, which wasn't found. Install it with: winget install Gyan.FFmpeg, then reopen this window.";
                MissingPanel.Visibility = Visibility.Visible;
            }

            SetFormat(ImageSequenceFormat.Png);
            _building = false;

            Loaded += async (_, _) =>
            {
                BodyScroller.MaxHeight = Math.Max(360, SystemParameters.WorkArea.Height - 220);
                Activate();
                FromBox.Focus();
                FromBox.SelectAll();
                await ProbeAsync();
            };
        }

        /// <summary>Reads the video's size, frame rate and length to pre-fill the fields; leaves source defaults when it can't.</summary>
        private async Task ProbeAsync()
        {
            if (_ffmpeg == null)
            {
                _probing = false;
                Refresh();
                return;
            }

            try
            {
                var info = await MediaToolkit.ProbeAsync(_ffmpeg, _path);
                if (!info.HasVideo)
                {
                    _loadError = "No video stream was found in this file.";
                    return;
                }

                _sourceWidth = info.Width;
                _sourceHeight = info.Height;
                _sourceFps = info.Fps;
                int frames = info.Fps > 0 && info.DurationSeconds > 0
                    ? Math.Max(1, (int)Math.Floor(info.DurationSeconds * info.Fps + 0.5))
                    : 0;

                var parts = new List<string> { Path.GetFileName(_path) };
                if (info.Width > 0 && info.Height > 0) parts.Add($"{info.Width} × {info.Height}");
                if (info.Fps > 0) parts.Add($"{FormatNumber(info.Fps)} fps");
                if (frames > 0) parts.Add($"{frames} frames");
                if (info.DurationSeconds > 0) parts.Add(CropDialog.FormatTime(info.DurationSeconds));
                FileInfoText.Text = string.Join("  •  ", parts);

                _building = true;
                try
                {
                    FromBox.Text = "1";
                    ToBox.Text = frames > 0 ? frames.ToString(CultureInfo.InvariantCulture) : "";
                    WidthBox.Text = info.Width > 0 ? info.Width.ToString(CultureInfo.InvariantCulture) : "0";
                    HeightBox.Text = info.Height > 0 ? info.Height.ToString(CultureInfo.InvariantCulture) : "0";
                    FpsBox.Text = info.Fps > 0 ? FormatNumber(info.Fps) : "0";
                }
                finally
                {
                    _building = false;
                }
                FromBox.SelectAll();
            }
            catch
            {
                _loadNote = "Couldn't read this video's size, frame rate or length; 0 keeps the source values.";
            }
            finally
            {
                _probing = false;
                Refresh();
            }
        }

        private void SetFormat(ImageSequenceFormat format)
        {
            bool previous = _building;
            _building = true;
            try
            {
                _format = format;
                PngChip.IsChecked = format == ImageSequenceFormat.Png;
                OpenExrChip.IsChecked = format == ImageSequenceFormat.OpenExr;

                BitDepthCombo.Items.Clear();
                if (format == ImageSequenceFormat.Png)
                {
                    BitDepthCombo.Items.Add(new ComboBoxItem { Content = "8-bit (standard)", Tag = 8 });
                    BitDepthCombo.Items.Add(new ComboBoxItem { Content = "16-bit (more precision)", Tag = 16 });
                    BitDepthCombo.SelectedIndex = _pngBitDepth == 16 ? 1 : 0;
                    FormatNote.Text = "PNG: lossless still images that open in any app, at 8 or 16 bits per channel.";
                    BitDepthNote.Text = "8-bit is standard sRGB PNG; 16-bit keeps more precision for editing and compositing.";
                }
                else
                {
                    BitDepthCombo.Items.Add(new ComboBoxItem { Content = "32-bit float (RGB)", Tag = 32 });
                    BitDepthCombo.SelectedIndex = 0;
                    FormatNote.Text = "OpenEXR: 32-bit float RGB frames for compositing and grading. They keep the video's own gamma (not converted to linear).";
                    BitDepthNote.Text = "OpenEXR is always 32-bit float here, with separate R, G and B channels.";
                }

                // Follow the format in the default folder until the user edits the folder themselves
                if (!_folderEdited) OutputBox.Text = ImageSequenceService.DefaultFolder(_path, _settings, format);
            }
            finally
            {
                _building = previous;
            }
            if (IsLoaded) Refresh();
        }

        private void OnFormatClick(object sender, RoutedEventArgs e)
        {
            if (_building) return;
            SetFormat(OpenExrChip.IsChecked == true ? ImageSequenceFormat.OpenExr : ImageSequenceFormat.Png);
        }

        private void OnOptionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_building) return;
            if (_format == ImageSequenceFormat.Png && BitDepthCombo.SelectedItem is ComboBoxItem { Tag: int bits })
                _pngBitDepth = bits;
            Refresh();
        }

        private void OnFieldChanged(object sender, TextChangedEventArgs e)
        {
            if (_building) return;
            Refresh();
        }

        /// <summary>Changing one side follows the video's shape on the other, until that one is typed in too.</summary>
        private void OnSizeChanged(object sender, TextChangedEventArgs e)
        {
            if (_building) return;
            bool isWidth = sender == WidthBox;
            if (isWidth) _widthEdited = true;
            else _heightEdited = true;

            if (_sourceWidth > 0 && _sourceHeight > 0 && !(isWidth ? _heightEdited : _widthEdited)
                && TryReadWhole(isWidth ? WidthBox.Text : HeightBox.Text, out int side))
            {
                double other = isWidth ? (double)side * _sourceHeight / _sourceWidth : (double)side * _sourceWidth / _sourceHeight;
                _building = true;
                try
                {
                    (isWidth ? HeightBox : WidthBox).Text = (side == 0 ? 0 : Math.Max(1, Math.Round(other))).ToString(CultureInfo.InvariantCulture);
                }
                finally
                {
                    _building = false;
                }
            }
            Refresh();
        }

        private void OnOutputChanged(object sender, TextChangedEventArgs e)
        {
            if (_building) return;
            _folderEdited = true;
            Refresh();
        }

        private void OnBrowseClick(object sender, RoutedEventArgs e)
        {
            string? initial = null;
            string current = OutputBox.Text.Trim();
            if (current.Length > 0)
            {
                try
                {
                    string full = Path.GetFullPath(current);
                    if (Directory.Exists(full))
                    {
                        initial = full;
                    }
                    else
                    {
                        string? parent = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(full));
                        if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent)) initial = parent;
                    }
                }
                catch
                {
                    // An invalid path starts the picker wherever Windows last was
                }
            }

            var picker = new Microsoft.Win32.OpenFolderDialog
            {
                Title = "Choose an output folder",
                Multiselect = false
            };
            if (initial != null) picker.InitialDirectory = initial;
            if (picker.ShowDialog(this) != true) return;

            _building = true;
            try
            {
                OutputBox.Text = picker.FolderName;
            }
            finally
            {
                _building = false;
            }
            _folderEdited = true;
            Refresh();
        }

        /// <summary>Reads and validates the fields. Returns the reason it can't export, or null with <paramref name="options"/> filled.</summary>
        private string? TryBuildOptions(List<string> warnings, out ImageSequenceOptions? options)
        {
            options = null;
            int bitDepth = (BitDepthCombo.SelectedItem as ComboBoxItem)?.Tag is int bits ? bits : 0;
            if (_format == ImageSequenceFormat.Png ? bitDepth is not (8 or 16) : bitDepth != 32)
                return "Choose a supported bit depth for this format.";

            if (!int.TryParse(FromBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int first) || first < 1)
                return "From must be a whole frame number of 1 or more.";
            int last = 0;
            string toText = ToBox.Text.Trim();
            if (toText.Length > 0)
            {
                if (!int.TryParse(toText, NumberStyles.Integer, CultureInfo.InvariantCulture, out last) || last < 1)
                    return "To must be a whole frame number, or blank for the last frame.";
                if (last < first) return "To must be the same as From or later.";
            }

            if (!TryReadWhole(WidthBox.Text, out int width))
                return "Width must be a whole number of pixels, or 0 to keep the source size.";
            if (!TryReadWhole(HeightBox.Text, out int height))
                return "Height must be a whole number of pixels, or 0 to keep the source size.";

            double frameRate = 0;
            string fpsText = FpsBox.Text.Trim();
            if (fpsText.Length > 0 &&
                (!double.TryParse(fpsText, NumberStyles.Float, CultureInfo.InvariantCulture, out frameRate)
                 || double.IsNaN(frameRate) || double.IsInfinity(frameRate) || frameRate < 0))
                return "Frame rate must be a number such as 24 or 29.97, or 0 for the source rate.";

            string folderText = OutputBox.Text.Trim();
            if (folderText.Length == 0) return "Choose an output folder.";
            string folder;
            try
            {
                folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folderText));
            }
            catch
            {
                return "The output folder isn't a valid path.";
            }
            if (File.Exists(folder)) return "The output path is a file. Choose a folder instead.";

            if (_loadNote != null) warnings.Add(_loadNote);
            options = new ImageSequenceOptions
            {
                Format = _format,
                BitDepth = bitDepth,
                FirstFrame = first,
                LastFrame = last,
                Width = width,
                Height = height,
                FrameRate = frameRate,
                OutputDirectory = folder
            };
            return null;
        }

        private static bool TryReadWhole(string text, out int value)
        {
            text = text.Trim();
            if (text.Length == 0)
            {
                value = 0;
                return true;
            }
            return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value) && value >= 0;
        }

        private void Refresh()
        {
            if (!IsLoaded) return;

            var warnings = new List<string>();
            ImageSequenceOptions? options = null;
            string? error;
            if (_loadError != null) error = _loadError;
            else if (_probing) error = "Reading the video…";
            else error = TryBuildOptions(warnings, out options);

            bool ok = error == null && options != null;
            bool failed = error != null && !_probing;
            SummaryText.Text = ok ? Describe(options!) : error ?? "";
            SummaryText.Foreground = (Brush)FindResource(failed ? "DangerBrush" : "TextPrimaryBrush");
            SummaryIcon.Text = failed ? "\uE783" : "\uE946";
            SummaryIcon.Foreground = (Brush)FindResource(failed ? "DangerBrush" : "TextSecondaryBrush");
            WarningText.Text = string.Join("\n", warnings);
            WarningText.Visibility = warnings.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            ConfirmButton.IsEnabled = ok;
        }

        private string Describe(ImageSequenceOptions o)
        {
            string format = o.Format == ImageSequenceFormat.OpenExr ? "OpenEXR" : "PNG";
            string bits = o.Format == ImageSequenceFormat.OpenExr ? "32-bit float" : $"{o.BitDepth}-bit";
            string frames = o.LastFrame == 0 ? $"frames {o.FirstFrame} to the end"
                          : o.LastFrame == o.FirstFrame ? $"frame {o.FirstFrame}"
                          : $"frames {o.FirstFrame}–{o.LastFrame}";
            string size = o.Width == 0 && o.Height == 0 ? "source size"
                        : o.Width > 0 && o.Height > 0 ? $"{o.Width} × {o.Height} px"
                        : o.Width > 0 ? $"{o.Width} px wide (aspect kept)"
                        : $"{o.Height} px tall (aspect kept)";
            string fps = o.FrameRate > 0 ? $"{FormatNumber(o.FrameRate)} fps"
                       : _sourceFps > 0 ? $"{FormatNumber(_sourceFps)} fps (source)"
                       : "source fps";
            string ext = ImageSequenceService.ExtensionFor(o.Format);
            string first = $"{ImageSequenceService.BaseName(_path)}_000001.{ext}";
            return $"{format}, {bits} · {frames} · {size} · {fps}  →  {Path.Combine(o.OutputDirectory, first)}";
        }

        private static string FormatNumber(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

        private void OnConfirmClick(object sender, RoutedEventArgs e)
        {
            Refresh();
            if (!ConfirmButton.IsEnabled) return;

            var warnings = new List<string>();
            if (TryBuildOptions(warnings, out var options) != null || options == null)
            {
                Refresh();
                return;
            }
            Result = new ToolParameters { ImageSequence = options };
            DialogResult = true;
        }

        private void OnCancelClick(object sender, RoutedEventArgs e) => DialogResult = false;

        private void OnHeaderMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed) DragMove();
        }
    }
}
