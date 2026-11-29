using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace PriexoVideoCropper.App
{
    internal static class Theme
    {
        public static readonly Color BgColor = Color.FromRgb(13, 15, 22);
        public static readonly Color CardColor = Color.FromRgb(22, 25, 36);
        public static readonly Color SurfaceColor = Color.FromRgb(30, 34, 48);
        public static readonly Color BorderColor = Color.FromRgb(46, 52, 74);
        public static readonly Color AccentColor = Color.FromRgb(124, 107, 255);
        public static readonly Color AccentHoverColor = Color.FromRgb(142, 127, 255);
        public static readonly Color CyanColor = Color.FromRgb(56, 232, 210);
        public static readonly Color SuccessColor = Color.FromRgb(34, 197, 94);
        public static readonly Color WarningColor = Color.FromRgb(245, 158, 11);
        public static readonly Color DangerColor = Color.FromRgb(239, 68, 68);
        public static readonly Color TextColor = Color.FromRgb(244, 246, 251);
        public static readonly Color MutedColor = Color.FromRgb(152, 162, 184);

        public static readonly SolidColorBrush BgBrush = Freeze(new SolidColorBrush(BgColor));
        public static readonly SolidColorBrush CardBrush = Freeze(new SolidColorBrush(CardColor));
        public static readonly SolidColorBrush SurfaceBrush = Freeze(new SolidColorBrush(SurfaceColor));
        public static readonly SolidColorBrush BorderBrush = Freeze(new SolidColorBrush(BorderColor));
        public static readonly SolidColorBrush AccentBrush = Freeze(new SolidColorBrush(AccentColor));
        public static readonly SolidColorBrush AccentHoverBrush = Freeze(new SolidColorBrush(AccentHoverColor));
        public static readonly SolidColorBrush CyanBrush = Freeze(new SolidColorBrush(CyanColor));
        public static readonly SolidColorBrush SuccessBrush = Freeze(new SolidColorBrush(SuccessColor));
        public static readonly SolidColorBrush WarningBrush = Freeze(new SolidColorBrush(WarningColor));
        public static readonly SolidColorBrush DangerBrush = Freeze(new SolidColorBrush(DangerColor));
        public static readonly SolidColorBrush TextBrush = Freeze(new SolidColorBrush(TextColor));
        public static readonly SolidColorBrush MutedBrush = Freeze(new SolidColorBrush(MutedColor));
        public static readonly SolidColorBrush MaskBrush = Freeze(new SolidColorBrush(Color.FromArgb(165, 8, 10, 16)));

        private static SolidColorBrush Freeze(SolidColorBrush b)
        {
            b.Freeze();
            return b;
        }

        public static Border MakeCard(UIElement child, Thickness? padding = null, Thickness? margin = null)
        {
            return new Border
            {
                Background = CardBrush,
                BorderBrush = BorderBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = padding ?? new Thickness(14),
                Margin = margin ?? new Thickness(0, 0, 0, 10),
                Child = child
            };
        }

        public static TextBlock MakeTitle(string text, double size = 14)
        {
            return new TextBlock
            {
                Text = text,
                Foreground = TextBrush,
                FontSize = size,
                FontWeight = FontWeights.SemiBold,
                FontFamily = new FontFamily("Segoe UI")
            };
        }

        public static TextBlock MakeMuted(string text, double size = 12)
        {
            return new TextBlock
            {
                Text = text,
                Foreground = MutedBrush,
                FontSize = size,
                FontFamily = new FontFamily("Segoe UI"),
                TextWrapping = TextWrapping.Wrap
            };
        }

        public static TextBox MakeTextBox(string initial = "", bool readOnly = false, double width = double.NaN)
        {
            var tb = new TextBox
            {
                Text = initial,
                IsReadOnly = readOnly,
                Background = SurfaceBrush,
                Foreground = TextBrush,
                CaretBrush = TextBrush,
                BorderBrush = BorderBrush,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(9, 6, 9, 6),
                FontSize = 12.5,
                FontFamily = new FontFamily("Segoe UI"),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            if (!double.IsNaN(width)) tb.Width = width;
            return tb;
        }

        public static ComboBox MakeComboBox(double width = double.NaN)
        {
            var cb = new ComboBox
            {
                Background = SurfaceBrush,
                Foreground = Brushes.Black,
                BorderBrush = BorderBrush,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8, 5, 8, 5),
                FontSize = 12.5,
                FontFamily = new FontFamily("Segoe UI")
            };
            if (!double.IsNaN(width)) cb.Width = width;
            return cb;
        }

        public static CheckBox MakeCheckBox(string label, bool isChecked = false)
        {
            return new CheckBox
            {
                Content = label,
                IsChecked = isChecked,
                Foreground = TextBrush,
                FontSize = 12.5,
                FontFamily = new FontFamily("Segoe UI"),
                VerticalContentAlignment = VerticalAlignment.Center
            };
        }

        public static Button MakeButton(string text, bool primary = false, bool danger = false)
        {
            SolidColorBrush bg = primary ? AccentBrush : (danger ? DangerBrush : SurfaceBrush);
            SolidColorBrush bd = primary ? AccentBrush : (danger ? DangerBrush : BorderBrush);

            var btn = new Button
            {
                Content = text,
                Background = bg,
                Foreground = TextBrush,
                BorderBrush = bd,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(14, 7, 14, 7),
                FontSize = 12.5,
                FontWeight = primary ? FontWeights.SemiBold : FontWeights.Normal,
                FontFamily = new FontFamily("Segoe UI"),
                Cursor = Cursors.Hand
            };

            var template = new ControlTemplate(typeof(Button));
            var borderFactory = new FrameworkElementFactory(typeof(Border));
            borderFactory.Name = "bd";
            borderFactory.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Button.BackgroundProperty));
            borderFactory.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Button.BorderBrushProperty));
            borderFactory.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Button.BorderThicknessProperty));
            borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
            borderFactory.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Button.PaddingProperty));

            var cpFactory = new FrameworkElementFactory(typeof(ContentPresenter));
            cpFactory.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cpFactory.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            borderFactory.AppendChild(cpFactory);
            template.VisualTree = borderFactory;

            var disabledTrigger = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabledTrigger.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45));
            template.Triggers.Add(disabledTrigger);

            btn.Template = template;
            return btn;
        }
    }
}
