using Microsoft.Extensions.Logging;
using OwlCore.Storage.System.IO;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace Files.App.Helpers
{
	public static class TransferHelpers
	{
		// A provider item has no drop path. An unauthorized path has no provider item.
		private readonly record struct PreparedItem(string? Path, IStorageItem? Item);

		internal static Task CopyLocationAsync(FileClipboard.Request request, ShellViewModel? shellViewModel, string path, bool recentFile = false)
			=> PublishAsync(request, DataPackageOperation.Copy, 1, _ => PrepareAsync(shellViewModel, path, recentFile ? StorageItemTypes.File : null));

		public static Task ExecuteTransferAsync(IReadOnlyList<IStorable> itemsToTransfer, ShellViewModel shellViewModel, StatusCenterViewModel statusViewModel, DataPackageOperation type = DataPackageOperation.Copy)
		{
			var request = FileClipboard.Begin();
			return PublishAsync(request, type, itemsToTransfer.Count, index =>
			{
				var storable = itemsToTransfer[index];
				var kind = storable switch
				{
					IFile => StorageItemTypes.File,
					IFolder => StorageItemTypes.Folder,
					_ => throw new ArgumentOutOfRangeException(nameof(storable)),
				};
				return PrepareAsync(shellViewModel, storable.Id, kind, storable is SystemFile or SystemFolder or IWindowsStorable);
			}, statusViewModel);
		}

		public static async Task ExecuteTransferAsync(IContentPageContext context, StatusCenterViewModel statusViewModel, DataPackageOperation type = DataPackageOperation.Copy)
		{
			var shellPage = context.ShellPage;
			if (shellPage?.SlimContentPage is not { } contentPage || !contentPage.IsItemSelected)
				return;

			var request = FileClipboard.Begin();
			var selection = context.SelectedItems.Select(item => (Item: item, item.ItemPath, item.PrimaryItemAttribute)).ToArray();
			var shellViewModel = shellPage.ShellViewModel;
			contentPage.ItemManipulationModel.RefreshItemsOpacity();
			if (type is DataPackageOperation.Move)
			{
				foreach (var (item, _, _) in selection)
				{
					if (item is not FtpItem)
						item.Opacity = Constants.UI.DimItemOpacity;
				}
			}

			var published = await PublishAsync(request, type, selection.Length, async index =>
			{
				var (item, path, kind) = selection[index];
				if (item is FtpItem ftpItem)
					return new PreparedItem(null, await ftpItem.ToStorageItem());

				return await PrepareAsync(shellViewModel, path, item is ZipItem ? StorageItemTypes.File : kind,
					item is not (RecycleBinItem or AlternateStreamItem or LibraryItem));
			}, statusViewModel);

			if (!published && request.IsCurrent && type is DataPackageOperation.Move)
				contentPage.ItemManipulationModel.RefreshItemsOpacity();
		}

		private static async Task<PreparedItem> PrepareAsync(ShellViewModel? shellViewModel, string? path, StorageItemTypes? kind, bool allowPath = true)
		{
			ArgumentNullException.ThrowIfNull(shellViewModel);
			ArgumentException.ThrowIfNullOrEmpty(path);
			IStorageItem? item = null;
			FileSystemStatusCode status = FileSystemStatusCode.Generic;

			// Home and sidebar locations have no declared kind. A recent item can be a file.
			if (kind is null or StorageItemTypes.Folder)
			{
				var folder = await shellViewModel.GetFolderFromPathAsync(path);
				item = folder.Result;
				status = folder.ErrorCode;
			}
			if (kind is StorageItemTypes.File || (kind is null && item is null && status != FileSystemStatusCode.Unauthorized))
			{
				var file = await shellViewModel.GetFileFromPathAsync(path);
				item = file.Result;
				status = file.ErrorCode;
			}

			var ordinary = allowPath && ShellFolderColumns.IsFileSystemPath(path) && !path.Contains('/') &&
				!path.StartsWith(@"\\SHELL\", StringComparison.OrdinalIgnoreCase) && !DriveHelpers.IsMtpPath(path) &&
				!path.StartsWith(@"\\.\", StringComparison.Ordinal) && !path.AsSpan(2).Contains(':') &&
				!ZipStorageFolder.IsZipPath(path, includeRoot: kind != StorageItemTypes.File);
			if (ordinary && status is FileSystemStatusCode.Unauthorized)
				return new PreparedItem(path, null);

			if (status != FileSystemStatusCode.Success || item is null)
				throw new SystemIO.IOException("Could not prepare the selected item.", (int)status);

			var usePath = ordinary && item is (SystemStorageFile or SystemStorageFolder or NativeStorageFile { IsAlternateStream: false }) &&
				string.Equals(item.Path, path, StringComparison.OrdinalIgnoreCase);
			return new PreparedItem(usePath ? path : null, item);
		}

		private static async Task<bool> PublishAsync(FileClipboard.Request request, DataPackageOperation type, int count,
			Func<int, Task<PreparedItem>> prepare, StatusCenterViewModel? statusViewModel = null)
		{
			StatusCenterItem? statusCenterItem = null;

			try
			{
				if (count > 50)
				{
					statusCenterItem = StatusCenterHelper.AddCard_Prepare();
					statusCenterItem.Progress.EnumerationCompleted = true;
					statusCenterItem.Progress.ItemsCount = count;
					statusCenterItem.Progress.ReportStatus(FileSystemStatusCode.InProgress);
				}

				var items = new PreparedItem[count];
				await Enumerable.Range(0, count).ParallelForEachAsync(async index =>
				{
					items[index] = await prepare(index);
					if (statusCenterItem is not null)
					{
						statusCenterItem.Progress.AddProcessedItemsCount(1);
						statusCenterItem.Progress.Report();
					}
				}, 10, statusCenterItem?.CancellationToken ?? CancellationToken.None);

				if (statusCenterItem?.CancellationToken.IsCancellationRequested == true)
					return request.Cancel();

				if (count > 0 && items.All(x => x.Path is not null))
					return await request.PublishPathsAsync(items.Select(x => x.Path!).ToArray(), type, allowLink: items.Any(x => x.Item is null));

				if (count > 0 && items.All(x => x.Item is not null))
					return await request.PublishVirtualAsync(items.Select(x => x.Item!).ToArray(), type);
			}
			catch (OperationCanceledException) when (statusCenterItem?.CancellationToken.IsCancellationRequested == true)
			{
				return request.Cancel();
			}
			catch (Exception ex)
			{
				App.Logger.LogWarning("Clipboard preparation failed: {ErrorCode}", ex.HResult);
			}
			finally
			{
				if (statusCenterItem is not null)
					statusViewModel?.RemoveItem(statusCenterItem);
			}

			request.Fail();
			return false;
		}
	}
}
