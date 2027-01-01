// Copyright (c) Files Community
// Licensed under the MIT License.

using Files.App.Helpers;

static void Check(bool ok, string message)
{
	if (!ok)
		throw new InvalidOperationException(message);
}

// A virtual provider cannot check an initial zero under the clipboard lock.
foreach (uint initial in new[] { 0u, 12u })
{
	uint clipboard = initial;
	var queue = new ClipboardQueue(() => clipboard);
	var request = queue.Begin();
	var paste = queue.CanPasteAsync();
	var dispatched = false;
	var published = await request.PublishAsync(expected =>
	{
		dispatched = true;
		Check(expected == clipboard, "Unexpected provider sequence");
		return Task.FromResult(++clipboard);
	});
	if (!published)
		request.Cancel();
	Check(dispatched == (initial != 0) && published == dispatched, "Unsafe provider dispatch at sequence zero");
	Check(await paste == published && clipboard == (initial == 0 ? 0u : 13u), "Incorrect provider publication");
}

// The native writer checks the original sequence under lock, even at zero.
foreach (var external in new[] { false, true })
{
	uint clipboard = 0;
	var queue = new ClipboardQueue(() => clipboard);
	var request = queue.Begin();
	var paste = queue.CanPasteAsync();
	if (external)
		clipboard = 7;
	var dispatched = false;
	var published = await request.PublishAsync(expected =>
	{
		dispatched = true;
		Check(expected == 0, "Replaced the initial clipboard precondition");
		return Task.FromResult(clipboard == expected ? ++clipboard : 0u);
	}, validatesUnderLock: true);
	Check(dispatched && published == !external, "First clipboard publication refused or stale request accepted");
	Check(await paste == !external && await queue.CanPasteAsync(), "Wrong first paste outcome");
	Check(clipboard == (external ? 7 : 1), "Changed the wrong clipboard");
}

foreach (var external in new[] { false, true })
{
	uint clipboard = 12;
	var queue = new ClipboardQueue(() => clipboard);
	var first = queue.Begin();
	var gate = new TaskCompletionSource<uint>(TaskCreationOptions.RunContinuationsAsynchronously);
	var cut = first.PublishAsync(_ => gate.Task);
	var earlyPaste = queue.CanPasteAsync();
	var second = queue.Begin();
	Check(!await earlyPaste, "Paste followed a superseded cut");
	var paste = queue.CanPasteAsync();
	bool dispatched = false;
	var copy = second.PublishAsync(expected =>
	{
		dispatched = true;
		Check(expected == 17, "Did not use the exact predecessor receipt");
		return Task.FromResult(clipboard == expected ? ++clipboard : 0u);
	});
	Check(!dispatched && !paste.IsCompleted, "Copy or paste raced an outstanding cut");
	clipboard = external ? 21u : 17u;
	gate.SetResult(17);
	Check(await cut && await copy == !external && await paste == !external, "Wrong publication or paste outcome");
	Check(clipboard == (external ? 21 : 18), "Lost newer content");
	Check(await queue.CanPasteAsync(), "A fresh paste cannot read the latest clipboard");
}

// The old writer can replace the clipboard, exit zero and provide no receipt.
uint observed = 104;
var uncertain = new ClipboardQueue(() => observed);
var receipt = new TaskCompletionSource<uint>(TaskCreationOptions.RunContinuationsAsynchronously);
var move = uncertain.Begin().PublishAsync(_ => receipt.Task);
var successor = uncertain.Begin().PublishAsync(expected => Task.FromResult(observed == expected ? ++observed : 0u));
var waiting = uncertain.CanPasteAsync();
observed = 108;
receipt.SetException(new EndOfStreamException());
try
{
	await move;
	throw new InvalidOperationException("Missing receipt was accepted");
}
catch (EndOfStreamException) { }
Check(!await successor && !await waiting && !await uncertain.CanPasteAsync(), "Unconfirmed cut became pasteable");
observed++;
Check(await uncertain.CanPasteAsync(), "New copy after lost receipt was blocked");

var value = 26u;
var lifecycle = new ClipboardQueue(() => value);
var failure = lifecycle.Begin();
var immediate = lifecycle.CanPasteAsync();
failure.Cancel();
Check(!await immediate && !await lifecycle.CanPasteAsync(), "Failed copy exposed the old move");
value++;
Check(await lifecycle.CanPasteAsync(), "External replacement was ignored");
var active = new TaskCompletionSource<uint>(TaskCreationOptions.RunContinuationsAsynchronously);
var publishing = lifecycle.Begin().PublishAsync(_ => active.Task);
var queued = lifecycle.Begin().PublishAsync(_ => throw new Exception("Late write"));
var closing = lifecycle.Stop();
Check(!closing.IsCompleted, "Shutdown lost its dispatched writer");
active.SetResult(++value);
await closing;
Check(await publishing && !await queued && !await lifecycle.CanPasteAsync(), "Shutdown admitted new work");
Console.WriteLine("PASS publication ordering, competing copy, paste gating and close");
