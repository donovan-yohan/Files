// Copyright (c) Files Community
// Licensed under the MIT License.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Files.App.Services
{
	/// <inheritdoc cref="IResourcesService"/>
	public sealed class ResourcesService : IResourcesService
	{
		private IAppThemeModeService AppThemeModeService { get; } = Ioc.Default.GetRequiredService<IAppThemeModeService>();
		private IUserSettingsService UserSettingsService { get; } = Ioc.Default.GetRequiredService<IUserSettingsService>();

		private (ResourceDictionary Dark, ResourceDictionary Light)? surfaceOverrides;

		public ResourcesService()
		{
			SetScrollInertiaEnabled(UserSettingsService.GeneralSettingsService.EnableSmoothScrolling);

			UserSettingsService.GeneralSettingsService.PropertyChanged += GeneralSettingsService_PropertyChanged;
			UserSettingsService.OnSettingChangedEvent += OnSharedSettingChanged;
		}

		private void OnSharedSettingChanged(object? sender, SettingChangedEventArgs e)
		{
			if (e.NewValue is not JsonElement || e.SettingName is not (
				nameof(IAppearanceSettingsService.AppThemeBackgroundColor) or
				nameof(IAppearanceSettingsService.AppThemeAddressBarBackgroundColor) or
				nameof(IAppearanceSettingsService.AppThemeToolbarBackgroundColor) or
				nameof(IAppearanceSettingsService.AppThemeSidebarBackgroundColor) or
				nameof(IAppearanceSettingsService.AppThemeFileAreaBackgroundColor) or
				nameof(IAppearanceSettingsService.AppThemeFileAreaSecondaryBackgroundColor) or
				nameof(IAppearanceSettingsService.AppThemeInfoPaneBackgroundColor) or
				nameof(IAppearanceSettingsService.AppThemeFontFamily)))
				return;

			// Remove overrides from each scope before reloading the saved settings.
			foreach (var key in new[]
			{
				"App.Theme.BackgroundBrush", "App.Theme.AddressBar.BackgroundBrush", "TabViewItemHeaderBackgroundSelected",
				"App.Theme.Toolbar.BackgroundBrush", "App.Theme.Sidebar.BackgroundBrush", "App.Theme.FileArea.BackgroundBrush",
				"App.Theme.FileArea.SecondaryBackgroundBrush", "App.Theme.InfoPane.BackgroundBrush", "ContentControlThemeFontFamily",
			})
			{
				Application.Current.Resources.Remove(key);
				surfaceOverrides?.Dark.Remove(key);
				surfaceOverrides?.Light.Remove(key);
			}
			this.LoadAppResources(UserSettingsService.AppearanceSettingsService);
		}

		private void GeneralSettingsService_PropertyChanged(object? sender, PropertyChangedEventArgs e)
		{
			if (e.PropertyName == nameof(IGeneralSettingsService.EnableSmoothScrolling))
			{
				SetScrollInertiaEnabled(UserSettingsService.GeneralSettingsService.EnableSmoothScrolling);
				ApplyResources();
			}
		}

		/// <inheritdoc/>
		public void SetAppThemeBackgroundColor(Color appThemeBackgroundColor)
		{
			SetSurfaceColor("App.Theme.BackgroundBrush", appThemeBackgroundColor);
		}

		/// <inheritdoc/>
		public void SetAppThemeAddressBarBackgroundColor(Color appThemeAddressBarBackgroundColor)
		{
			SetSurfaceColor("App.Theme.AddressBar.BackgroundBrush", appThemeAddressBarBackgroundColor);

			// Keep the stock profile's tab match in normal themes only.
			if (!CaelestiaStyle.IsConfigured)
			{
				const string key = "TabViewItemHeaderBackgroundSelected";
				var overrides = GetSurfaceOverrides();
				overrides.Dark[key] = appThemeAddressBarBackgroundColor;
				overrides.Light[key] = appThemeAddressBarBackgroundColor;
			}
		}

		/// <inheritdoc/>
		public void SetAppThemeToolbarBackgroundColor(Color appThemeToolbarBackgroundColor)
		{
			SetSurfaceColor("App.Theme.Toolbar.BackgroundBrush", appThemeToolbarBackgroundColor);
		}

		/// <inheritdoc/>
		public void SetAppThemeSidebarBackgroundColor(Color appThemeSidebarBackgroundColor)
		{
			const string key = "App.Theme.Sidebar.BackgroundBrush";
			var overrides = GetSurfaceOverrides();
			overrides.Dark[key] = new SolidColorBrush(appThemeSidebarBackgroundColor);
			if (!CaelestiaStyle.IsConfigured)
				overrides.Light[key] = new SolidColorBrush(appThemeSidebarBackgroundColor);
		}

		/// <inheritdoc/>
		public void SetAppThemeFileAreaBackgroundColor(Color appThemeFileAreaBackgroundColor)
		{
			SetSurfaceColor("App.Theme.FileArea.BackgroundBrush", appThemeFileAreaBackgroundColor);
		}

		/// <inheritdoc/>
		public void SetAppThemeFileAreaSecondaryBackgroundColor(Color appThemeFileAreaSecondaryBackgroundColor)
		{
			SetSurfaceColor("App.Theme.FileArea.SecondaryBackgroundBrush", appThemeFileAreaSecondaryBackgroundColor);
		}

		/// <inheritdoc/>
		public void SetAppThemeInfoPaneBackgroundColor(Color appThemeInfoPaneBackgroundColor)
		{
			SetSurfaceColor("App.Theme.InfoPane.BackgroundBrush", appThemeInfoPaneBackgroundColor);
		}

		private void SetSurfaceColor(string key, Color color)
		{
			if (CaelestiaStyle.IsConfigured)
				GetSurfaceOverrides().Dark[key] = new SolidColorBrush(color);
			else
				Application.Current.Resources[key] = color;
		}

		private (ResourceDictionary Dark, ResourceDictionary Light) GetSurfaceOverrides()
		{
			if (surfaceOverrides is { } overrides)
				return overrides;

			var dark = new ResourceDictionary();
			var light = new ResourceDictionary();
			var dictionary = new ResourceDictionary();
			dictionary.ThemeDictionaries["Dark"] = dark;
			dictionary.ThemeDictionaries["Light"] = light;
			// Never fall back to saved normal-theme colors in contrast.
			dictionary.ThemeDictionaries["HighContrast"] = new ResourceDictionary();
			Application.Current.Resources.MergedDictionaries.Add(dictionary);
			surfaceOverrides = (dark, light);
			return (dark, light);
		}

		/// <inheritdoc/>
		public void SetAppThemeFontFamily(string contentControlThemeFontFamily)
		{
			Application.Current.Resources["ContentControlThemeFontFamily"] = CaelestiaStyle.IsConfigured
				? new FontFamily(contentControlThemeFontFamily)
				: contentControlThemeFontFamily;
		}

		/// <inheritdoc/>
		public void SetScrollInertiaEnabled(bool enableScrollInertia)
		{
			Application.Current.Resources["App.ScrollInertiaEnabled"] = enableScrollInertia;
		}

		/// <inheritdoc/>
		public void ApplyResources()
		{
			AppThemeModeService.ApplyResources();
		}
	}
}
