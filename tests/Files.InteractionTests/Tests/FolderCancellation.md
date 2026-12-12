# Folder cancellation (manual Windows regression)

1. Start opening a slow folder. Once the tab spinner appears, navigate Home in that tab before enumeration completes. Check that the spinner stops and Refresh works. Release the old load. It must not scroll, select, or update Home.
2. Repeat with a second slow folder instead of Home. Hold the second load open. Releasing the first load must not stop the second spinner. Completing the second load should stop it.
3. Keep two image rows visible. Pause the writer for image A so it has a pending thumbnail retry. Refresh only B's thumbnail and finish writing A. A should receive its thumbnail without scrolling. Repeat with several selected rows excluding A.
4. Repeat while recycling A before its retry. The replacement row must not display A's thumbnail.
5. Pause a dimension lookup before its UI update. Rotate that image and wait for the new dimensions, then release the old update. Check that both dimensions and the contextual label stay current. Repeat on a share with the background lookup.
6. Sort by tag and pause a tag read during enumeration. Navigate away and release the read. Verify that the old batch reads no more tags and publishes no tags. Reopen the folder and check the sort order, including rows below the viewport.
7. Add a file after local enumeration but before the watcher starts. Verify that it appears once. Repeat with the reconciliation scan paused, navigate to another folder, then resume. Only changes to the new folder may appear there.
8. Pause a thumbnail load on a disposable file. Change its extension from another app, then release the original load. Check the new icon and type. Group by tag and verify that the old path no longer holds up regrouping.
9. Pause folder A's watcher just before it exits. Navigate to B, pause B's queue consumer and create a file in B. Resume A, then B. The new file must appear exactly once without a refresh. Repeat with a library and check both constituent folders.
