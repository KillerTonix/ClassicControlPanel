using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ClassicControlPanel.ViewModels;

namespace ClassicControlPanel.Views.CustomDialogs
{
    /// <summary>
    /// Small modal input dialog for a PromptRequest (User Accounts tasks): a blue heading, an optional text and
    /// warning, labelled text/password boxes or radio choices with descriptions, and OK/Cancel in a grey band,
    /// laid out like the Windows 7 dialogs (Segoe UI 9pt, #003399 heading).
    /// </summary>
    public sealed class PromptDialog : Window
    {
        private readonly PromptRequest _request;
        private readonly Dictionary<string, Func<string>> _readers = new Dictionary<string, Func<string>>();
        private readonly TextBlock _error;

        public PromptDialog(PromptRequest request)
        {
            _request = request;
            Title = request.Title ?? "Control Panel";
            Width = 460;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            FontFamily = new FontFamily("Segoe UI");
            FontSize = 12;
            UseLayoutRounding = true;
            Background = Brushes.White;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            DialogChrome.Attach(this);

            var body = new StackPanel { Margin = new Thickness(18, 14, 18, 14) };
            body.Children.Add(new TextBlock
            {
                Text = request.Heading ?? request.Title,
                FontSize = 15,
                TextWrapping = TextWrapping.Wrap,
                Foreground = (Brush)FindResource("Win7.HeaderBrush"),
                Margin = new Thickness(0, 0, 0, 10)
            });
            if (!string.IsNullOrEmpty(request.Text))
                body.Children.Add(new TextBlock { Text = request.Text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });
            if (!string.IsNullOrEmpty(request.Warning))
                body.Children.Add(new TextBlock
                {
                    Text = request.Warning,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = (Brush)FindResource("Win7.GrayTextBrush"),
                    Margin = new Thickness(0, 0, 0, 10)
                });

            Control first = null;
            foreach (var field in request.Fields)
            {
                var control = AddField(body, field);
                first = first ?? control;
            }

            _error = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Foreground = (Brush)FindResource("Win7.ErrorBrush"),
                Margin = new Thickness(0, 4, 0, 0),
                Visibility = Visibility.Collapsed
            };
            body.Children.Add(_error);

            var ok = new Button { Content = request.OkText ?? "OK", IsDefault = true, Style = (Style)FindResource("DialogButton") };
            ok.Click += (s, e) => Accept();
            var cancel = new Button { Content = "Cancel", IsCancel = true, Style = (Style)FindResource("DialogButton") };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);

            var root = new StackPanel();
            root.Children.Add(body);
            root.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0xF0, 0xF0, 0xF0)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xDF, 0xDF, 0xDF)),
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(12, 10, 12, 10),
                Child = buttons
            });
            Content = root;

            Loaded += (s, e) => first?.Focus();
        }

        public IDictionary<string, string> Result { get; private set; }

        private Control AddField(Panel body, PromptField field)
        {
            if (field.Kind == "choice")
            {
                RadioButton firstRadio = null;
                string group = "g" + field.Key;
                var radios = new List<KeyValuePair<RadioButton, string>>();
                foreach (var choice in field.Choices)
                {
                    var radio = new RadioButton
                    {
                        Content = choice.Label,
                        GroupName = group,
                        IsChecked = choice.Value == field.Value,
                        Margin = new Thickness(0, 4, 0, 2)
                    };
                    body.Children.Add(radio);
                    if (!string.IsNullOrEmpty(choice.Description))
                        body.Children.Add(new TextBlock
                        {
                            Text = choice.Description,
                            TextWrapping = TextWrapping.Wrap,
                            Foreground = (Brush)FindResource("Win7.GrayTextBrush"),
                            Margin = new Thickness(18, 0, 0, 6)
                        });
                    radios.Add(new KeyValuePair<RadioButton, string>(radio, choice.Value));
                    firstRadio = firstRadio ?? radio;
                }
                _readers[field.Key] = () => radios.FirstOrDefault(r => r.Key.IsChecked == true).Value ?? field.Value;
                return radios.FirstOrDefault(r => r.Key.IsChecked == true).Key ?? firstRadio;
            }

            if (!string.IsNullOrEmpty(field.Label))
                body.Children.Add(new TextBlock { Text = field.Label, Margin = new Thickness(0, 2, 0, 3) });

            if (field.Kind == "password")
            {
                var box = new PasswordBox { Height = 22, Width = 220, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 8) };
                System.Windows.Automation.AutomationProperties.SetName(box, field.Label ?? field.Key);
                body.Children.Add(box);
                _readers[field.Key] = () => box.Password;
                return box;
            }

            var text = new TextBox
            {
                Text = field.Value ?? string.Empty,
                Height = 22,
                Width = 220,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalContentAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 8)
            };
            if (field.MaxLength > 0) text.MaxLength = field.MaxLength;
            System.Windows.Automation.AutomationProperties.SetName(text, field.Label ?? field.Key);
            text.Loaded += (s, e) => text.SelectAll();
            body.Children.Add(text);
            _readers[field.Key] = () => text.Text;
            return text;
        }

        private void Accept()
        {
            var values = _readers.ToDictionary(r => r.Key, r => r.Value());
            string error = _request.Validate?.Invoke(values);
            if (!string.IsNullOrEmpty(error))
            {
                _error.Text = error;
                _error.Visibility = Visibility.Visible;
                return;
            }
            Result = values;
            DialogResult = true;
        }
    }
}
