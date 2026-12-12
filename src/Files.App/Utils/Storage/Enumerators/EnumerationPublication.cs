// Copyright (c) Files Community
// Licensed under the MIT License.

namespace Files.App.Utils.Storage
{
	internal enum EnumerationUpdate
	{
		Skip,
		ApplyUnsorted,
		SortAndApply,
	}

	internal sealed class EnumerationPublication
	{
		private const int PreviewSortLimit = 10_000;
		private int lastCount;
		private long lastMilliseconds;

		// A skipped page can be the last sortable prefix before large previews append unsorted rows.
		public bool ShouldSortBeforeAppend(int count, int incoming, bool isFinal) =>
			!isFinal && count > lastCount && count <= PreviewSortLimit && incoming > PreviewSortLimit - count;

		public EnumerationUpdate GetUpdate(int count, long milliseconds, bool isFinal)
		{
			if (isFinal)
				return EnumerationUpdate.SortAndApply;

			if (count <= lastCount)
				return EnumerationUpdate.Skip;

			// Preview immediately, then wait for the list to double or for slow providers to make progress.
			var elapsed = milliseconds - lastMilliseconds;
			if (lastCount > 0 && (elapsed < 500 || (count < 2L * lastCount && elapsed < 2_000)))
				return EnumerationUpdate.Skip;

			lastCount = count;
			lastMilliseconds = milliseconds;
			return count <= PreviewSortLimit ? EnumerationUpdate.SortAndApply : EnumerationUpdate.ApplyUnsorted;
		}
	}
}
