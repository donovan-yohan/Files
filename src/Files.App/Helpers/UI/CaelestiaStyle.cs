// Copyright (c) Files Community
// SPDX-License-Identifier: MPL-2.0

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using System.Globalization;
using System.IO;
using System.Numerics;
using Windows.Storage;
using Windows.UI;
using Windows.UI.ViewManagement;
using XamlApplication = Microsoft.UI.Xaml.Application;

namespace Files.App.Helpers;

internal sealed class CaelestiaStyle
{
	private static readonly Lazy<CaelestiaStyle?> Configuration = new(Read);
	private static readonly AccessibilitySettings Accessibility = new();
	private static readonly UISettings SystemSettings = new();
	private static readonly FontFamily MaterialRounded = new("Material Symbols Rounded");
	private static readonly Lazy<Dictionary<string, string>> LocationGlyphs = new(() => new(StringComparer.OrdinalIgnoreCase)
	{
		[Constants.UserEnvironmentPaths.DesktopPath] = "\uE30C",
		[Constants.UserEnvironmentPaths.DownloadsPath] = "\uF090",
		[System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyDocuments)] = "\uE873",
		[System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyPictures)] = "\uE410",
		[System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyMusic)] = "\uE405",
		[System.Environment.GetFolderPath(System.Environment.SpecialFolder.MyVideos)] = "\uE04A",
		[Constants.UserEnvironmentPaths.RecycleBinPath] = "\uE872",
		[Constants.UserEnvironmentPaths.MyComputerPath] = "\uE30A",
		[Constants.UserEnvironmentPaths.NetworkFolderPath] = "\uEB2F",
	});

	public static CaelestiaStyle? Current =>
		Configuration.Value is { } style && !Accessibility.HighContrast ? style : null;

	internal static bool IsConfigured => Configuration.Value is not null;

	private readonly double cornerRadius;
	private readonly double panelRadius;
	private readonly double padding;
	private readonly double surfaceInset;
	private readonly double motionMilliseconds;
	private readonly float overshoot;
	private readonly float overshootAt;
	private readonly bool roundedIcons;
	private readonly Color accent;
	private readonly Color onAccent;
	private readonly Color selected;
	private readonly Color hover;
	private readonly Color pressed;
	private readonly Color panel;
	private readonly Color outline;
	private Style? contextMenuStyle;

	private CaelestiaStyle(JsonElement settings)
	{
		cornerRadius = Number("cornerRadius", 10, 0, 16);
		panelRadius = Number("panelRadius", 16, 0, 24);
		padding = Number("padding", 8, 0, 18);
		surfaceInset = Number("surfaceInset", 8, 0, 18);
		motionMilliseconds = Number("motionMilliseconds", 220, 0, 420);
		overshoot = (float)Number("overshoot", 0.018, 0, 0.045);
		overshootAt = (float)Number("overshootAt", 0.72, 0.15, 0.85);
		accent = ReadColor("accent", 0xffb0ca);
		onAccent = ReadColor("onAccent", 0x541d34);
		selected = ReadColor("selected", 0x5a3f48);
		hover = ReadColor("hover", 0x3c2e33);
		pressed = ReadColor("pressed", 0x49343c);
		panel = ReadColor("panel", 0x302327);
		outline = ReadColor("outline", 0x5a454d);
		if (settings.TryGetProperty("iconPack", out var icon) && icon.ValueKind == JsonValueKind.String && icon.GetString() == "MaterialRounded")
		{
			using var fonts = new System.Drawing.Text.InstalledFontCollection();
			roundedIcons = fonts.Families.Any(family => family.Name == "Material Symbols Rounded");
		}

		double Number(string key, double fallback, double min, double max) =>
			settings.TryGetProperty(key, out var element) && element.ValueKind == JsonValueKind.Number && element.TryGetDouble(out var value) && double.IsFinite(value)
				? Math.Clamp(value, min, max) : fallback;

		Color ReadColor(string key, uint fallback)
		{
			if (settings.TryGetProperty(key, out var element) && element.ValueKind == JsonValueKind.String &&
				element.GetString() is { Length: 7 } hex && hex[0] == '#' &&
				uint.TryParse(hex.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var parsed))
				fallback = parsed;

			return Color.FromArgb(255, (byte)(fallback >> 16), (byte)(fallback >> 8), (byte)fallback);
		}
	}

	private static CaelestiaStyle? Read()
	{
		try
		{
			var path = Path.Combine(ApplicationData.Current.LocalFolder.Path, "settings", "caelestia-style.json");
			if (!File.Exists(path))
				return null;

			using var stream = File.OpenRead(path);
			using var json = JsonDocument.Parse(stream);
			return json.RootElement.ValueKind == JsonValueKind.Object ? new CaelestiaStyle(json.RootElement) : null;
		}
		catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or System.Runtime.InteropServices.ExternalException)
		{
			Debug.WriteLine(ex);
			return null;
		}
	}

	public void ApplyResources()
	{
		var resources = XamlApplication.Current.Resources;
		resources["ControlCornerRadius"] = new CornerRadius(cornerRadius);
		resources["OverlayCornerRadius"] = new CornerRadius(panelRadius);
		resources["GridViewThumbnailCornerRadius"] = new CornerRadius(cornerRadius / 2);
		resources["DetailsLayoutThumbnailCornerRadius"] = new CornerRadius(cornerRadius / 2);
		resources["TabViewItemHeaderIconMargin"] = new Thickness(padding, 0, padding / 2, 0);
		resources["App.Theme.Toolbar.Margin"] = new Thickness(0, surfaceInset, 0, 4);
		resources["App.Theme.Toolbar.CornerRadius"] = new CornerRadius(cornerRadius);
		resources["App.Theme.Sidebar.FloatingMargin"] = new Thickness(8, surfaceInset, 2, 8);
		resources["App.Theme.Sidebar.FloatingCornerRadius"] = new CornerRadius(panelRadius);
		var accentBrush = new SolidColorBrush(accent);
		var onAccentBrush = new SolidColorBrush(onAccent);
		resources["AccentFillColorDefaultBrush"] = accentBrush;
		resources["AccentTextFillColorPrimaryBrush"] = accentBrush;
		resources["TextOnAccentFillColorPrimaryBrush"] = onAccentBrush;
		foreach (var state in new[] { "Checked", "Indeterminate" })
		{
			foreach (var interaction in new[] { "", "PointerOver", "Pressed" })
			{
				resources[$"CheckBoxCheckBackgroundFill{state}{interaction}"] = accentBrush;
				resources[$"CheckBoxCheckBackgroundStroke{state}{interaction}"] = accentBrush;
				resources[$"CheckBoxCheckGlyphForeground{state}{interaction}"] = onAccentBrush;
			}
		}
		foreach (var view in new[] { "ListView", "GridView" })
		{
			resources[$"{view}ItemCheckBoxSelectedBrush"] = accentBrush;
			resources[$"{view}ItemFocusVisualPrimaryBrush"] = accentBrush;
			resources[$"{view}ItemFocusBorderBrush"] = accentBrush;
		}
		resources["SubtleFillColorSecondaryBrush"] = new SolidColorBrush(hover);
		resources["SubtleFillColorTertiaryBrush"] = new SolidColorBrush(pressed);
		resources["TabViewItemHeaderBackgroundSelected"] = new SolidColorBrush(selected);
		resources["TabViewItemHeaderBackgroundPointerOver"] = new SolidColorBrush(hover);
		resources["TabViewItemHeaderBackgroundPressed"] = new SolidColorBrush(pressed);
		resources["GridViewItemBackgroundSelected"] = new SolidColorBrush(selected);
		resources["GridViewItemBackgroundSelectedPointerOver"] = new SolidColorBrush(pressed);
		resources["ListViewItemBackgroundSelected"] = new SolidColorBrush(selected);
		resources["ListViewItemBackgroundSelectedPointerOver"] = new SolidColorBrush(pressed);
	}

	public Style ContextMenuStyle => contextMenuStyle ??= new Style(typeof(MenuFlyoutPresenter))
	{
		Setters =
		{
			new Setter(Control.BackgroundProperty, new SolidColorBrush(panel)),
			new Setter(Control.BorderBrushProperty, new SolidColorBrush(outline)),
			new Setter(Control.BorderThicknessProperty, new Thickness(1)),
			new Setter(Control.CornerRadiusProperty, new CornerRadius(panelRadius)),
			new Setter(Control.PaddingProperty, new Thickness(padding / 2)),
		},
	};

	public FontIcon? SectionIcon(SectionType section)
	{
		if (!roundedIcons)
			return null;

		var glyph = section switch
		{
			SectionType.Home => "\uE88A",
			SectionType.Pinned => "\uF10D",
			SectionType.Library => "\uE02F",
			SectionType.Drives => "\uE1DB",
			SectionType.CloudDrives => "\uE2BD",
			SectionType.Network => "\uEB2F",
			SectionType.WSL => "\uEB8E",
			SectionType.FileTag => "\uF05B",
			_ => null,
		};

		return glyph is null ? null : CreateIcon(glyph);
	}

	public FontIcon? LocationIcon(string? path, bool isPinnedFolder)
	{
		if (!roundedIcons || string.IsNullOrEmpty(path))
			return null;

		if (LocationGlyphs.Value.TryGetValue(path.TrimEnd('\\', '/'), out var glyph))
			return CreateIcon(glyph);

		return isPinnedFolder ? CreateIcon("\uE2C7") : null;
	}

	private static FontIcon CreateIcon(string glyph) => new() { FontFamily = MaterialRounded, Glyph = glyph, FontSize = 18 };

	public void AnimateEntrance(FrameworkElement element, float startingScale)
	{
		if (motionMilliseconds <= 0 || !SystemSettings.AnimationsEnabled || element.XamlRoot is null)
			return;

		var visual = ElementCompositionPreview.GetElementVisual(element);
		visual.CenterPoint = new Vector3((float)element.ActualWidth / 2, (float)element.ActualHeight / 2, 0);
		var animation = visual.Compositor.CreateVector3KeyFrameAnimation();
		animation.Duration = TimeSpan.FromMilliseconds(motionMilliseconds);
		animation.InsertKeyFrame(0, new Vector3(startingScale, startingScale, 1));
		var peak = 1 + overshoot * (1 - startingScale) / 0.045f;
		animation.InsertKeyFrame(overshootAt, new Vector3(peak, peak, 1));
		animation.InsertKeyFrame(1, Vector3.One);
		visual.StartAnimation("Scale", animation);
	}
}
