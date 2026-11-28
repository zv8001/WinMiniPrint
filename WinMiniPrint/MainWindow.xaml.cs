using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Interop;

namespace WinMiniPrint;

public partial class MainWindow : Window
{
    private BitmapSource? _originalBitmap;
    private string? _photoPath;
    private Point? _dragStart;
    private Point? _dragLast;
    private string? _dragAxis;
    private bool _busy;
    private bool _uiReady;
    private double _offsetX;
    private double _offsetY;

    public MainWindow()
    {
        InitializeComponent();
        _uiReady = true;
        AddressBox.Text = Environment.GetEnvironmentVariable("ZOEMINI_ADDRESS") ?? string.Empty;
        RefreshImage();
        UpdateTransforms();
    }

    private void License_Click(object sender, RoutedEventArgs e)
    {
        new LicenseWindow { Owner = this }.ShowDialog();
    }

    private void ChoosePhoto_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Choose a photo",
            Filter = "Image files|*.jpg;*.jpeg;*.png;*.bmp;*.tif;*.tiff;*.gif|All files|*.*",
            CheckFileExists = true,
            Multiselect = false,
        };
        if (dialog.ShowDialog(this) != true)
            return;

        try
        {
            var decoder = BitmapDecoder.Create(new Uri(dialog.FileName), BitmapCreateOptions.PreservePixelFormat,
                BitmapCacheOption.OnLoad);
            _originalBitmap = decoder.Frames[0];
            _originalBitmap.Freeze();
            _photoPath = dialog.FileName;
            PhotoPathText.Text = _photoPath;
            PhotoPathText.ToolTip = _photoPath;
            RotationSlider.Value = 0;
            ZoomSlider.Value = 1;
            _offsetX = _offsetY = 0;
            RefreshImage();
            UpdateTransforms();
            StatusLine.Text = "Photo loaded. Adjust the crop, then print when ready.";
            ProgressText.Text = "Photo ready";
            PrintProgress.Value = 0;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not open that image.\n\n{ex.Message}", "Image error",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void RefreshImage()
    {
        if (_originalBitmap is null)
        {
            PhotoPreview.Source = null;
            NoPhotoOverlay.Visibility = Visibility.Visible;
            PrintButton.IsEnabled = false;
            return;
        }

        BitmapSource displayImage = _originalBitmap;
        if (AutoRotateCheckBox.IsChecked == true && displayImage.PixelWidth > displayImage.PixelHeight)
        {
            var rotated = new TransformedBitmap(displayImage, new RotateTransform(90));
            rotated.Freeze();
            displayImage = rotated;
        }

        PhotoPreview.Source = displayImage;
        PhotoPreview.Stretch = FitCheckBox.IsChecked == true ? Stretch.Uniform : Stretch.UniformToFill;
        NoPhotoOverlay.Visibility = Visibility.Collapsed;
        PrintButton.IsEnabled = !_busy;
    }

    private void AutoRotate_Changed(object sender, RoutedEventArgs e)
    {
        if (_uiReady)
            RefreshImage();
    }

    private void RotationSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (SnapCheckBox?.IsChecked == true)
        {
            double snapped = Math.Round(RotationSlider.Value / 5.0, MidpointRounding.AwayFromZero) * 5.0;
            if (Math.Abs(snapped - RotationSlider.Value) > 0.001)
            {
                RotationSlider.Value = snapped;
                return;
            }
        }
        RotationText.Text = $"{Math.Round(RotationSlider.Value)}°";
        UpdateTransforms();
    }

    private void ZoomSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        ZoomText.Text = $"{ZoomSlider.Value:0.00}×";
        UpdateTransforms();
    }

    private void UpdateTransforms()
    {
        if (PhotoPreview is null)
            return;
        PreviewScale.ScaleX = ZoomSlider.Value;
        PreviewScale.ScaleY = ZoomSlider.Value;
        PreviewRotation.Angle = RotationSlider.Value;
        PreviewTranslation.X = _offsetX;
        PreviewTranslation.Y = _offsetY;
    }

    private void FrameCanvas_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_busy || _originalBitmap is null)
            return;
        _dragStart = _dragLast = e.GetPosition(FrameCanvas);
        _dragAxis = null;
        FrameCanvas.CaptureMouse();
        e.Handled = true;
    }

    private void FrameCanvas_MouseMove(object sender, MouseEventArgs e)
    {
        if (_dragLast is not Point last || e.LeftButton != MouseButtonState.Pressed)
            return;
        Point current = e.GetPosition(FrameCanvas);
        double dx = current.X - last.X;
        double dy = current.Y - last.Y;
        if (SnapCheckBox.IsChecked == true && _dragStart is Point start)
        {
            if (_dragAxis is null && (Math.Abs(current.X - start.X) >= 3 || Math.Abs(current.Y - start.Y) >= 3))
                _dragAxis = Math.Abs(current.X - start.X) >= Math.Abs(current.Y - start.Y) ? "x" : "y";
            if (_dragAxis == "x") dy = 0;
            if (_dragAxis == "y") dx = 0;
        }

        _offsetX = Math.Clamp(_offsetX + dx, -FrameCanvas.Width * 2, FrameCanvas.Width * 2);
        _offsetY = Math.Clamp(_offsetY + dy, -FrameCanvas.Height * 2, FrameCanvas.Height * 2);
        _dragLast = current;
        UpdateTransforms();
    }

    private void FrameCanvas_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _dragStart = _dragLast = null;
        _dragAxis = null;
        FrameCanvas.ReleaseMouseCapture();
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        RotationSlider.Value = 0;
        ZoomSlider.Value = 1;
        _offsetX = _offsetY = 0;
        UpdateTransforms();
    }

    private void FitCheckBox_Click(object sender, RoutedEventArgs e)
    {
        if (_uiReady)
            RefreshImage();
    }

    private string? GetAddress()
    {
        string address = AddressBox.Text.Trim();
        string digits = new(address.Where(Uri.IsHexDigit).ToArray());
        if (digits.Length == 12)
            return string.Join(":", Enumerable.Range(0, 6).Select(i => digits.Substring(i * 2, 2).ToUpperInvariant()));

        MessageBox.Show(this, "Enter or select the printer's 12-digit Bluetooth address.",
            "Printer address required", MessageBoxButton.OK, MessageBoxImage.Information);
        AddressBox.Focus();
        AddressBox.SelectAll();
        return null;
    }

    private void SelectPrinter_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var selected = WindowsBluetoothPicker.Select(new WindowInteropHelper(this).Handle);
            if (selected is null)
            {
                StatusLine.Text = "No printer selected.";
                return;
            }
            AddressBox.Text = selected.Value.Address;
            StatusLine.Text = $"Selected {selected.Value.Name} ({selected.Value.Address}).";
            PrinterDetailsText.Text = "Ready to check printer";
        }
        catch (Exception ex)
        {
            StatusLine.Text = $"Bluetooth picker error: {ex.Message}";
        }
    }

    private async void CheckPrinter_Click(object sender, RoutedEventArgs e)
    {
        string? address = GetAddress();
        if (address is null)
            return;

        SetBusy(true, "Connecting to printer…");
        try
        {
            var result = await Task.Run(() =>
            {
                using var printer = new PrinterClient(address);
                printer.Connect();
                PrinterInfo info = printer.GetInfo();
                PrinterStatus status = printer.GetStatus();
                PrinterSettings settings = printer.GetSettings();
                string details = $"{info.Model}  ·  {status.Power.Battery}% battery";
                string more = $"Serial {info.Serial}  ·  FW {settings.Firmware}  ·  {status.QueueName}  ·  Auto-off {settings.AutoPowerOff} min";
                string line = status.BlockingReason is null ? "Printer is ready." : status.BlockingReason;
                return (details, more, line);
            });
            PrinterDetailsText.Text = result.details;
            StatusLine.Text = result.line;
            ProgressText.Text = result.more;
            PrintProgress.Value = 0;
        }
        catch (Exception ex)
        {
            StatusLine.Text = "Could not connect to the printer.";
            PrinterDetailsText.Text = ex.Message;
            MessageBox.Show(this, ex.Message, "Printer connection failed",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            SetBusy(false, "Ready");
        }
    }

    private async void Print_Click(object sender, RoutedEventArgs e)
    {
        string? address = GetAddress();
        if (address is null)
            return;
        if (_originalBitmap is null)
        {
            MessageBox.Show(this, "Choose a photo first.", "No photo selected",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        SetBusy(true, "Preparing photo…");
        try
        {
            byte[] jpeg = PhotoComposer.CreateJpeg(FrameCanvas, EnhanceCheckBox.IsChecked == true);
            ProgressText.Text = $"Photo prepared · {jpeg.Length / 1024.0:0} KB · Connecting…";
            await Task.Run(() =>
            {
                using var printer = new PrinterClient(address);
                printer.Connect();
                printer.PrintJpeg(jpeg, (stage, percentage) =>
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        ProgressText.Text = stage;
                        PrintProgress.Value = percentage;
                    })));
            });
            StatusLine.Text = "Print complete.";
            ProgressText.Text = "Photo printed successfully";
            PrintProgress.Value = 100;
            MessageBox.Show(this, "The printer finished the photo.", "Print complete",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            StatusLine.Text = "The print did not complete.";
            ProgressText.Text = ex.Message;
            MessageBox.Show(this, ex.Message, "Print failed",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            SetBusy(false, ProgressText.Text);
        }
    }

    private void SetBusy(bool busy, string message)
    {
        _busy = busy;
        AddressBox.IsEnabled = !busy;
        SelectPrinterButton.IsEnabled = !busy;
        CheckPrinterButton.IsEnabled = !busy;
        ChoosePhotoButton.IsEnabled = !busy;
        RotationSlider.IsEnabled = !busy;
        ZoomSlider.IsEnabled = !busy;
        SnapCheckBox.IsEnabled = !busy;
        FitCheckBox.IsEnabled = !busy;
        AutoRotateCheckBox.IsEnabled = !busy;
        EnhanceCheckBox.IsEnabled = !busy;
        ResetButton.IsEnabled = !busy;
        PrintButton.IsEnabled = !busy && _originalBitmap is not null;
        if (busy)
            PrintProgress.Value = 0;
        ProgressText.Text = message;
    }
}
