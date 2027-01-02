SKY CO-OP REBORN - UNOFFICIAL BUILD
Built from @REPO@ commit @COMMIT@
Not made or supported by Filigrani. Do not report its bugs upstream.

This replaces two DLLs in an existing Sky Co-op Reborn (RebornV1) install.
Keep everything else you have: MelonLoader 0.7.3, ModSettings 2.2.6,
ModComponent 7.1.0, the "skycoop" asset file and the voice/network libraries.

INSTALL (both players, from the same zip)
1. Close the game and unzip this whole folder somewhere.
2. Open PowerShell in the unzipped folder and run, with your own game path:

   powershell -ExecutionPolicy Bypass -File .\Install.ps1 -Game "E:\SteamLibrary\steamapps\common\TheLongDark"

   It backs up %LocalAppData%\Hinterland\TheLongDark next to itself, copies
   your original DLLs to TheLongDark\SkyCoop-original-dlls, then installs.
3. Compare the two hashes it prints with the other player's. They must match.

AUTOMATIC UPDATES
Joining a host that runs a newer release downloads that release from
@REPO@, backs up your saves and replaces the two DLLs.
Restart the game afterwards. The DLLs it replaced are kept in
TheLongDark\SkyCoop-previous-dlls. To turn it off: Options, Mod Settings,
Sky Co-op: Reborn, "Update automatically when joining".

SWAP BACK (both players)
Run the same command with -Restore on the end. It puts the original DLLs back.
It does not touch your saves. To undo save changes too, close the game, rename
the current TheLongDark save folder, and rename a backup to TheLongDark.
Steam Cloud can put newer saves back, so turn it off for the game first.

LIBRARIES.txt lists the library versions this was built against and their
SHA-256 hashes, for checking the copies you already have.
LICENSE is Sky Co-op's MIT license. It has to stay with every copy.
