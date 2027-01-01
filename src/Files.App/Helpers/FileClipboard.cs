// Copyright (c) Files Community
// Licensed under the MIT License.

using Microsoft.Extensions.Logging;
using Windows.ApplicationModel;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Win32;

namespace Files.App.Helpers
{
	internal static class FileClipboard
	{
		private static readonly ClipboardQueue Queue = new(() => PInvoke.GetClipboardSequenceNumber());
		private static uint pendingSequence;
		internal static bool IsClosing => Queue.IsClosing;
		internal static Request Begin() => new(Queue.Begin());
		internal static Task StopAcceptingRequests() => Queue.Stop();
		internal static Task<bool> CanPasteAsync() => Queue.CanPasteAsync();

		internal static void PersistPendingItems()
		{
			// Only virtual providers depend on this process after publication. Package identity
			// alone would also match another Files window's clipboard.
			if (pendingSequence != 0 && IsOurClipboard() && pendingSequence == PInvoke.GetClipboardSequenceNumber())
				Clipboard.Flush();
		}

		private static unsafe bool IsOurClipboard()
		{
			uint processId = 0;
			return PInvoke.GetWindowThreadProcessId(PInvoke.GetClipboardOwner(), &processId) != 0 && processId == Environment.ProcessId;
		}

		internal sealed class Request(ClipboardQueue.Intent intent)
		{
			internal bool IsCurrent => intent.IsCurrent;

			internal Task<bool> PublishPathsAsync(IReadOnlyList<string> paths, DataPackageOperation operation, bool allowLink = false)
			{
				var effect = operation == DataPackageOperation.Copy && allowLink ? operation | DataPackageOperation.Link : operation;
				return PublishAsync(sequence => ClipboardWriter.PublishAsync(paths, (uint)effect, sequence, intent.IsLatest), validatesUnderLock: true);
			}

			// Provider objects cannot be reconstructed from file names in the native helper.
			internal Task<bool> PublishVirtualAsync(IReadOnlyList<IStorageItem> items, DataPackageOperation operation)
			{
				return PublishAsync(sequence =>
				{
					var package = new DataPackage { RequestedOperation = operation };
					package.Properties.PackageFamilyName = Package.Current.Id.FamilyName;
					package.SetStorageItems(items, false);
					if (!IsCurrent || items.Count == 0 || sequence != PInvoke.GetClipboardSequenceNumber())
						return Task.FromResult(0u);

					Clipboard.SetContent(package);
					pendingSequence = PInvoke.GetClipboardSequenceNumber();
					return Task.FromResult(IsOurClipboard() ? pendingSequence : 0u);
				}, validatesUnderLock: false);
			}

			private async Task<bool> PublishAsync(Func<uint, Task<uint>> write, bool validatesUnderLock)
			{
				try
				{
					if (await intent.PublishAsync(write, validatesUnderLock))
						return true;
				}
				catch (Exception ex)
				{
					App.Logger.LogWarning("Clipboard publication failed: {ErrorCode}", ex.HResult);
				}

				Fail();
				return false;
			}

			internal bool Cancel()
			{
				intent.Cancel();
				return false;
			}

			internal void Fail()
			{
				intent.Cancel();
				if (IsCurrent)
					_ = DialogDisplayHelper.ShowDialogAsync(Strings.ClipboardWriteFailedTitle.GetLocalizedResource(), Strings.ClipboardWriteFailedMessage.GetLocalizedResource());
			}
		}
	}
}
