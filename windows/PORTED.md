The Windows port matches the Mac app as of commit 92f6ce2.

These parts of the Mac app have no Windows counterpart, on purpose:

- Trackpad taps, and the flight's cut-out of the subject of a photo (Apple's Vision).
- Names for pictures from what is in them: Windows' language model answers only packaged apps.
- The picture growing out of its thumbnail as a drag starts: Windows fixes the drag picture first.
- The soft fade at the ends of the shelf's list: WinUI has no mask that works over Acrylic.

To catch up later, port `git diff 92f6ce2 HEAD -- Snapario SnaparioCore` the same way and update this commit id.
