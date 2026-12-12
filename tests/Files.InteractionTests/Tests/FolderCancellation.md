# Folder cancellation (manual Windows regression)

1. Start opening a slow folder. Once the tab spinner appears, navigate Home in that tab before enumeration completes. Check that the spinner stops and Refresh works. Release the old load. It must not scroll, select, or update Home.
2. Repeat with a second slow folder instead of Home. Hold the second load open. Releasing the first load must not stop the second spinner. Completing the second load should stop it.
3. Keep two image rows visible. Pause the writer for image A so it has a pending thumbnail retry. Refresh only B's thumbnail and finish writing A. A should receive its thumbnail without scrolling. Repeat with several selected rows excluding A.
4. Repeat while recycling A before its retry. The replacement row must not display A's thumbnail.
5. Pause a dimension lookup before its UI update. Rotate that image and wait for the new dimensions, then release the old update. Check that both dimensions and the contextual label stay current. Repeat on a share with the background lookup.
