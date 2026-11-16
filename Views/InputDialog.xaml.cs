using System.Windows;
using System.Windows.Input;

namespace MinasokoLauncher.Views
{
    public partial class InputDialog : Window
    {
        public string Value => ValueBox.Text;

        public InputDialog(string title, string message, string initial)
        {
            InitializeComponent();
            Title = title;
            TitleText.Text = title;
            MessageText.Text = message;
            ValueBox.Text = initial ?? "";
            Loaded += (s, e) => { ValueBox.Focus(); ValueBox.SelectAll(); Activate(); };
        }

        private void Ok_Click(object sender, RoutedEventArgs e) => DialogResult = true;
        private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

        private void ValueBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) DialogResult = true;
            else if (e.Key == Key.Escape) DialogResult = false;
        }

        private void Border_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource is not System.Windows.Controls.TextBox) try { DragMove(); } catch { }
        }
    }
}
