WolvenKit for macOS — First Launch Instructions
===============================================

1. Drag "WolvenKit.app" into the "Applications" folder.

2. Because this open-source build is not yet signed with a paid Apple Developer ID,
   macOS Gatekeeper will show a security warning the first time you open it.

How to open WolvenKit (choose either option):

Option A — System Settings (no Terminal needed):
  1. Try opening WolvenKit once, then click "Done" on the warning dialog.
  2. Open System Settings -> Privacy & Security.
  3. Scroll down to the Security section and click "Open Anyway" next to WolvenKit.

Option B — Terminal (one command):
  xattr -dr com.apple.quarantine /Applications/WolvenKit.app

After doing this once, WolvenKit will open normally every time.
