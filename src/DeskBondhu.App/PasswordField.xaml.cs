using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace DeskBondhu.App;

// A password box with a button that shows what was typed.
public partial class PasswordField : UserControl
{
    public PasswordField() => InitializeComponent();

    public string Label
    {
        get => (string)Caption.Content;
        set
        {
            Caption.Content = value;
            AutomationProperties.SetName(HiddenBox, value);
            AutomationProperties.SetName(VisibleBox, value);
        }
    }

    public string Hint
    {
        get => HintText.Text;
        set => HintText.Text = value;
    }

    public string Password => ShowButton.IsChecked == true ? VisibleBox.Text : HiddenBox.Password;

    public void Clear()
    {
        ShowButton.IsChecked = false;
        HiddenBox.Clear();
        VisibleBox.Clear();
    }

    private void Text_Changed(object sender, RoutedEventArgs e) =>
        HintText.Visibility = Password.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

    private void Show_Changed(object sender, RoutedEventArgs e)
    {
        var show = ShowButton.IsChecked == true;
        if (show)
        {
            VisibleBox.Text = HiddenBox.Password;
        }
        else
        {
            HiddenBox.Password = VisibleBox.Text;
            VisibleBox.Clear();
        }

        VisibleBox.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        HiddenBox.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
    }
}
