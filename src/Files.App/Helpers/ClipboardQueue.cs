// Copyright (c) Files Community
// Licensed under the MIT License.

namespace Files.App.Helpers
{
	// Admission and completion run on the UI thread. Only the writer's identity check crosses threads.
	internal sealed class ClipboardQueue(Func<uint> readSequence)
	{
		private Intent? current;
		private uint unconfirmed;
		private Task<Commit> active = Task.FromResult(default(Commit));
		private readonly record struct Commit(uint Before, uint After);
		internal bool IsClosing { get; private set; }

		internal Intent Begin()
		{
			var intent = new Intent(this, IsClosing ? 0 : readSequence());
			if (!IsClosing)
				Interlocked.Exchange(ref current, intent)?.Cancel();
			return intent;
		}

		internal Task Stop()
		{
			IsClosing = true;
			current?.Cancel();
			return active;
		}

		internal async Task<bool> CanPasteAsync()
		{
			var intent = current;
			return !IsClosing && (intent is null || await intent.CanPasteAsync());
		}

		internal sealed class Intent(ClipboardQueue queue, uint sequence)
		{
			private readonly Task<Commit> predecessor = queue.active;
			private readonly TaskCompletionSource<bool> ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
			internal bool IsLatest() => ReferenceEquals(Volatile.Read(ref queue.current), this);
			internal bool IsCurrent => !queue.IsClosing && IsLatest();
			internal void Cancel() => ready.TrySetResult(false);

			// Only advance beyond the captured sequence on a receipt from our specific predecessor.
			private async Task<uint> ExpectedAsync()
			{
				var prior = await predecessor;
				return prior.Before == sequence && prior.After != 0 ? prior.After : sequence;
			}

			internal async Task<bool> CanPasteAsync()
			{
				var settled = ready.Task.IsCompleted;
				var succeeded = await ready.Task;
				if (!IsCurrent || succeeded || !settled)
					return IsCurrent && succeeded;

				// A failed copy must not silently paste a previous cut. A later external copy is usable.
				var expected = await ExpectedAsync();
				return IsCurrent && queue.SequenceChanged(expected);
			}

			internal async Task<bool> PublishAsync(Func<uint, Task<uint>> write, bool validatesUnderLock = false)
			{
				var expected = await ExpectedAsync();
				// Only the native writer can distinguish a fresh clipboard from an unavailable one under lock.
				if (!IsCurrent || (expected == 0 && !validatesUnderLock) || ready.Task.IsCompleted)
					return false;

				var completion = new TaskCompletionSource<Commit>(TaskCreationOptions.RunContinuationsAsynchronously);
				queue.active = completion.Task;
				uint committed = 0;
				try
				{
					committed = await write(expected);
					return committed != 0;
				}
				catch
				{
					// A cut may have committed before the writer lost its receipt. Never mistake
					// that sequence for a peer's copy, even after a queued successor fails.
					queue.MarkUnconfirmed();
					throw;
				}
				finally
				{
					completion.SetResult(new(expected, committed));
					ready.TrySetResult(committed != 0);
				}
			}
		}

		private void MarkUnconfirmed() => unconfirmed = readSequence();

		private bool SequenceChanged(uint expected)
		{
			var now = readSequence();
			return now != 0 && now != expected && now != unconfirmed;
		}
	}
}
