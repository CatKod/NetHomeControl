using System.Windows;

namespace NetHomeControl.Client;

public partial class InputDialog : Window
{
    public string Value1 => TxtField1.Text.Trim();
    public string Value2 => TxtField2.Text.Trim();

    public InputDialog(
        string title,
        string label1,
        string initial1 = "",
        string? label2 = null,
        string initial2 = "")
    {
        InitializeComponent();
        Title = title;
        TxtHeading.Text = title;
        LblField1.Text = label1;
        TxtField1.Text = initial1;

        if (!string.IsNullOrWhiteSpace(label2))
        {
            PnlField2.Visibility = Visibility.Visible;
            LblField2.Text = label2;
            TxtField2.Text = initial2;
        }

        Loaded += (_, _) =>
        {
            TxtField1.Focus();
            TxtField1.SelectAll();
        };
    }

    private void BtnOk_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(TxtField1.Text))
        {
            MessageBox.Show(this, "Vui lòng nhập thông tin bắt buộc.", Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            TxtField1.Focus();
            return;
        }

        DialogResult = true;
    }
}
