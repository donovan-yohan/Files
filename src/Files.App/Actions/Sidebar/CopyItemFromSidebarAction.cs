// Copyright (c) Files Community
// SPDX-License-Identifier: MPL-2.0

namespace Files.App.Actions
{
	[GeneratedRichCommand]
	internal sealed partial class CopyItemFromSidebarAction : ObservableObject, IAction
	{
		private readonly IContentPageContext context;
		private readonly ISidebarContext SidebarContext;

		public string Label
			=> Strings.Copy.GetLocalizedResource();

		public string Description
			=> Strings.CopyItemDescription.GetLocalizedFormatResource(1);

		public ActionCategory Category
			=> ActionCategory.FileSystem;

		public RichGlyph Glyph
			=> new(themedIconStyle: "App.ThemedIcons.Copy");

		public bool IsExecutable
			=> GetIsExecutable();

		public bool IsAccessibleGlobally
			=> false;

		public CopyItemFromSidebarAction()
		{
			context = Ioc.Default.GetRequiredService<IContentPageContext>();
			SidebarContext = Ioc.Default.GetRequiredService<ISidebarContext>();
		}

		public async Task ExecuteAsync(object? parameter = null)
		{
			if (SidebarContext.RightClickedItem is not { } item || item.MenuOptions?.IsLocationItem != true || IsNonCopyableLocation(item))
				return;

			var request = FileClipboard.Begin();
			await TransferHelpers.CopyLocationAsync(request, context.ShellPage?.ShellViewModel, item.Path!);
		}

		private bool GetIsExecutable()
		{
			var item = SidebarContext.RightClickedItem;

			return SidebarContext.IsItemRightClicked
				&& item is not null
				&& item.MenuOptions!.IsLocationItem
				&& !IsNonCopyableLocation(item);
		}

		private bool IsNonCopyableLocation(INavigationControlItem item)
		{
			if (string.IsNullOrEmpty(item.Path))
				return true;

			var normalizedPath = Constants.UserEnvironmentPaths.ShellPlaces.GetValueOrDefault(
				item.Path.ToUpperInvariant(),
				item.Path);

			return item.Path.StartsWith("tag:", StringComparison.OrdinalIgnoreCase) ||
				string.Equals(item.Path, "Home", StringComparison.OrdinalIgnoreCase) ||
				string.Equals(item.Path, "Settings", StringComparison.OrdinalIgnoreCase) ||
				string.Equals(normalizedPath, Constants.UserEnvironmentPaths.RecycleBinPath, StringComparison.OrdinalIgnoreCase) ||
				string.Equals(normalizedPath, Constants.UserEnvironmentPaths.NetworkFolderPath, StringComparison.OrdinalIgnoreCase) ||
				string.Equals(normalizedPath, Constants.UserEnvironmentPaths.MyComputerPath, StringComparison.OrdinalIgnoreCase);
		}
	}
}
