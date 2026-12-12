// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.App.Utils.Storage;
using System;
using static Files.App.Utils.Storage.EnumerationUpdate;

var pages = new EnumerationPublication();
Check(pages, 0, 0, Skip);
Check(pages, 8, 1, SortAndApply);
for (int page = 1; page <= 100; page++)
	Check(pages, 8 + page * 300, 1 + page, Skip);
Check(pages, 30_008, 102, SortAndApply, isFinal: true);

var crossing = new EnumerationPublication();
Check(crossing, 8, 1, SortAndApply);
Check(crossing, 9_908, 100, Skip);
if (!crossing.ShouldSortBeforeAppend(9_908, 300, false) ||
	crossing.ShouldSortBeforeAppend(9_908, 92, false) ||
	crossing.ShouldSortBeforeAppend(9_908, 300, true) ||
	crossing.ShouldSortBeforeAppend(8, 10_000, false))
	throw new InvalidOperationException("Only an unpublished prefix crossing the preview limit needs sorting.");
Check(crossing, 10_208, 200, Skip);
Check(crossing, 10_508, 550, ApplyUnsorted);
Check(crossing, 10_512, 560, SortAndApply, isFinal: true);

var slow = new EnumerationPublication();
Check(slow, 5_000, 25, SortAndApply);
Check(slow, 10_000, 524, Skip);
Check(slow, 10_000, 525, SortAndApply);
Check(slow, 10_001, 1_025, Skip);
Check(slow, 10_001, 2_524, Skip);
Check(slow, 10_001, 2_525, ApplyUnsorted);
Check(slow, 10_001, 4_525, Skip);
Check(slow, 10_001, 4_526, SortAndApply, isFinal: true);
Check(new EnumerationPublication(), 0, 0, SortAndApply, isFinal: true);

static void Check(EnumerationPublication policy, int count, long milliseconds, EnumerationUpdate expected, bool isFinal = false)
{
	var actual = policy.GetUpdate(count, milliseconds, isFinal);
	if (actual != expected)
		throw new InvalidOperationException($"{count} rows at {milliseconds} ms: expected {expected}, got {actual}");
}
