using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using System;
using System.Collections.Generic;
using System.Linq;

namespace HaloShift
{
    public partial class DisplaySettingsWindow : Window
    {
        private static DisplaySettingsWindow? _instance;
        private readonly List<MonitorRow> _rows = new();
        private TextBlock? _validationText;

        public DisplaySettingsWindow()
        {
            InitializeComponent();
            _validationText = this.FindControl<TextBlock>("ValidationText");
            LoadMonitors();

            Closed += (_, __) =>
            {
                if (_instance == this)
                    _instance = null;
            };
        }

        public static bool IsOpen => _instance?.IsVisible == true;

        public static void ShowOrActivate()
        {
            if (_instance?.IsVisible == true)
            {
                _instance.Activate();
                return;
            }

            _instance = new DisplaySettingsWindow();
            _instance.Show();
            _instance.Activate();
        }

        private void LoadMonitors()
        {
            var monitorList = this.FindControl<StackPanel>("MonitorList");
            if (monitorList == null)
                return;

            monitorList.Children.Clear();
            _rows.Clear();

            var activeMonitors = DisplayManager.GetActiveMonitors();
            var settings = AppSettings.Load().MonitorSettings;
            var settingsByName = settings.ToDictionary(
                s => s.DisplayDeviceName,
                StringComparer.OrdinalIgnoreCase);

            int index = 1;
            foreach (var monitor in activeMonitors)
            {
                bool enabled;
                bool isPrimary = monitor.IsPrimary;

                if (settingsByName.TryGetValue(monitor.DisplayDeviceName, out var saved))
                {
                    enabled = saved.EnabledWhenControllerConnected;
                }
                else
                {
                    // Default: primary monitor stays enabled; all others are disabled
                    // when a controller is connected.
                    enabled = isPrimary;
                }

                var row = CreateRow(index, monitor, enabled, isPrimary);
                row.CheckBox.IsCheckedChanged += CheckBox_IsCheckedChanged;
                _rows.Add(row);
                monitorList.Children.Add(row.Container);
                index++;
            }

            EnsureAtLeastOneEnabled();
        }

        private void CheckBox_IsCheckedChanged(object? sender, RoutedEventArgs e)
        {
            EnsureAtLeastOneEnabled();
        }

        private void EnsureAtLeastOneEnabled()
        {
            if (_rows.Count == 0)
                return;

            bool anyEnabled = _rows.Any(r => r.CheckBox.IsChecked == true);
            if (anyEnabled)
                return;

            // Re-enable the primary monitor if it exists; otherwise the first monitor.
            var fallback = _rows.FirstOrDefault(r => r.Monitor.IsPrimary) ?? _rows[0];
            fallback.CheckBox.IsChecked = true;
        }

        private static MonitorRow CreateRow(int index, MonitorInfo monitor, bool enabled, bool isPrimary)
        {
            var checkBox = new CheckBox
            {
                IsChecked = enabled,
                IsEnabled = !isPrimary,
                VerticalAlignment = VerticalAlignment.Center
            };

            var label = new TextBlock
            {
                Text = $"Monitor {index}: {monitor.FriendlyName} ({monitor.ModelCode})",
                Foreground = Brushes.White,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap
            };

            var subLabel = new TextBlock
            {
                Text = monitor.IsPrimary ? "Primary" : monitor.HardwareId,
                Foreground = new SolidColorBrush(Color.Parse("#FF999999")),
                FontSize = 10,
                VerticalAlignment = VerticalAlignment.Center
            };

            var textStack = new StackPanel
            {
                Spacing = 2,
                Children = { label, subLabel }
            };

            var grid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*"),
                Children = { checkBox, textStack }
            };
            Grid.SetColumn(textStack, 1);
            grid.Margin = new Thickness(0, 4);

            return new MonitorRow
            {
                Container = grid,
                CheckBox = checkBox,
                Monitor = monitor
            };
        }

        private bool ValidateAtLeastOneEnabled()
        {
            bool anyEnabled = _rows.Any(r => r.CheckBox.IsChecked == true);
            if (_validationText != null)
                _validationText.IsVisible = !anyEnabled;
            return anyEnabled;
        }

        private void Save()
        {
            if (!ValidateAtLeastOneEnabled())
                return;

            var settings = AppSettings.Load();
            settings.MonitorSettings = _rows.Select(r => new MonitorSetting
            {
                DisplayDeviceName = r.Monitor.DisplayDeviceName,
                FriendlyName = r.Monitor.FriendlyName,
                HardwareId = r.Monitor.HardwareId,
                ModelCode = r.Monitor.ModelCode,
                EnabledWhenControllerConnected = r.CheckBox.IsChecked == true
            }).ToList();
            settings.Save();

            Close();
        }

        private void TitleBar_PointerPressed(object? sender, PointerPressedEventArgs e)
        {
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                BeginMoveDrag(e);
        }

        private void CloseButton_Click(object? sender, RoutedEventArgs e)
        {
            Close();
        }

        private void RefreshButton_Click(object? sender, RoutedEventArgs e)
        {
            LoadMonitors();
        }

        private void SaveButton_Click(object? sender, RoutedEventArgs e)
        {
            Save();
        }

        private void InitializeComponent()
        {
            AvaloniaXamlLoader.Load(this);
        }

        private class MonitorRow
        {
            public Grid Container { get; set; } = new();
            public CheckBox CheckBox { get; set; } = new();
            public MonitorInfo Monitor { get; set; } = new();
        }
    }
}
