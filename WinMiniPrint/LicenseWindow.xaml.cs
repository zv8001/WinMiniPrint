using System.IO;
using System.Reflection;
using System.Windows;

namespace WinMiniPrint;

public partial class LicenseWindow : Window
{
    public LicenseWindow()
    {
        InitializeComponent();
        using Stream license = Assembly.GetExecutingAssembly()
            .GetManifestResourceStream("WinMiniPrint.LICENSE.txt")
            ?? throw new InvalidOperationException("The embedded MIT license resource is missing.");
        using var reader = new StreamReader(license);
        LicenseTextBox.Text = reader.ReadToEnd().TrimEnd();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
