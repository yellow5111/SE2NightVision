using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Threading;

namespace SE2NightVision;

internal static class NightVisionOverlay
{
	private static Window? _window;

	private static TextBlock? _label;

	public static void Post()
	{
		if (Application.Current == null)
		{
			return;
		}
		Dispatcher.UIThread.Post(() =>
		{
			try
			{
				Refresh();
			}
			catch (Exception ex)
			{
				NightVisionPlugin.Log("[NightVision] Overlay failed: " + ex.Message);
			}
		});
	}

	private static void Refresh()
	{
		VisionConfig current = VisionConfig.Current;
		VisionMode mode = VisionModes.Mode;
		bool flag = mode != VisionMode.Normal && current.ShowIndicator;
		Window window = (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
		if (window == null)
		{
			return;
		}
		if (_window != window || _label == null)
		{
			if (!flag)
			{
				return;
			}
			OverlayLayer overlayLayer = OverlayLayer.GetOverlayLayer(window);
			if (overlayLayer == null)
			{
				return;
			}
			_window = window;
			_label = new TextBlock
			{
				Text = "NV",
				FontSize = 18.0,
				FontWeight = FontWeight.Bold,
				IsHitTestVisible = false
			};
			overlayLayer.Children.Add(_label);
			Canvas.SetLeft(_label, 24.0);
			Canvas.SetTop(_label, 20.0);
			NightVisionPlugin.Log("[NightVision] Indicator created.");
		}
		_label.Text = ((mode == VisionMode.Thermal) ? "TH" : "NV");
		_label.Foreground = ((mode == VisionMode.Thermal) ? new SolidColorBrush(Colors.White) : new SolidColorBrush(Color.FromRgb(current.PhosphorR, current.PhosphorG, current.PhosphorB)));
		_label.IsVisible = flag;
	}
}
