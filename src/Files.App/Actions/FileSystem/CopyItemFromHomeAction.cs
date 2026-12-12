// Copyright (c) Files Community
// SPDX-License-Identifier: MPL-2.0

namespace Files.App.Actions
{
	[GeneratedRichCommand]
	internal sealed partial class CopyItemFromHomeAction : ObservableObject, IAction
	{
		private readonly IContentPageContext context;
		private readonly IHomePageContext HomePageContext;

		public string Label
			=> Strings.Copy.GetLocalizedResource();

		public string Description
			=> Strings.CopyItemDescription.GetLocalizedFormatResource(1);

		public ActionCategory Category
			=> ActionCategory.FileSystem;

		public RichGlyph Glyph
			=> new(themedIconStyle: "App.ThemedIcons.Copy");

		public bool IsAccessibleGlobally
			=> false;

		public bool IsExecutable
			=> GetIsExecutable();

		public CopyItemFromHomeAction()
		{
			context = Ioc.Default.GetRequiredService<IContentPageContext>();
			HomePageContext = Ioc.Default.GetRequiredService<IHomePageContext>();
		}

		public async Task ExecuteAsync(object? parameter = null)
		{
			if (HomePageContext.RightClickedItem is not { } item || IsNonCopyableLocation(item))
				return;

			var request = FileClipboard.Begin();
			await TransferHelpers.CopyLocationAsync(request, context.ShellPage?.ShellViewModel, item.Path!, item is RecentItem);
		}

		private bool GetIsExecutable()
		{
			var item = HomePageContext.RightClickedItem;

			return HomePageContext.IsAnyItemRightClicked
				&& item is not null
				&& !IsNonCopyableLocation(item);
		}

		private bool IsNonCopyableLocation(WidgetCardItem item)
		{
			if (string.IsNullOrEmpty(item.Path))
				return true;

			var normalizedPath = Constants.UserEnvironmentPaths.ShellPlaces.GetValueOrDefault(
				item.Path.ToUpperInvariant(),
				item.Path);

			return string.Equals(normalizedPath, Constants.UserEnvironmentPaths.RecycleBinPath, StringComparison.OrdinalIgnoreCase) ||
				string.Equals(normalizedPath, Constants.UserEnvironmentPaths.NetworkFolderPath, StringComparison.OrdinalIgnoreCase) ||
				string.Equals(normalizedPath, Constants.UserEnvironmentPaths.MyComputerPath, StringComparison.OrdinalIgnoreCase);
		}
	}
}
