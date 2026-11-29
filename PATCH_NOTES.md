# FontOrg3.exe patch notes

`FontOrg3.exe` (Font Organizer v3.15.04.07, by Al Jones) is a .NET 4.0 / VB.NET WinForms
assembly. No source code exists, but the assembly is **not obfuscated**, so it decompiles
cleanly with ILSpy and can be patched at IL level. That is what was done here, using
[Mono.Cecil](https://github.com/jbevain/cecil). The patch tool and the C# helper whose
body was transplanted into the EXE live in `patch-tools/` so the patch is reproducible.

* `FontOrg3.exe` – **patched** binary (this is the one you run)
* `FontOrg3.original.exe` – byte-for-byte copy of the unpatched binary (also kept in git history)
* `FontOrg3.exe.config` – two new user settings added (`optRenamer`, `strRenamer`)

The patched assembly was decompiled again to confirm the changes, and checked with
Microsoft's `ILVerify` against the .NET Framework 4.0 reference assemblies:
**371 of 371 methods verify**. (The only reported error, "Failed to load assembly
`Interop.IWshRuntimeLibrary`" in `Main.CreateLink`, is pre-existing – the original EXE
reports exactly the same, because that COM-interop DLL is not shipped in the repo; it only
affects the *Create Shortcuts* option.) Assembly references, embedded resources, icon,
version info and the entry point are unchanged. The binary could **not** be executed here
(Linux, no Windows/.NET Framework), so please test on Windows as described below.

---

## Bug 1 – "... override reality" always greyed out

### What was wrong
In `frmOptions.InitializeComponent` the designer code contained an unconditional
`cbOverrideReality.Enabled = False`, and nothing anywhere ever set it back to `True`.
There was also no `CheckedChanged` handler on *Use Assumption*. So the box could never be
ticked in the UI.

The *setting* itself was fine: `cbOverrideReality` is data-bound to
`My.Settings.optOverrideReality`, and the sorting code (`ProcessFON`, `ProcessType1`,
`ProcessTTF` in `Main`) already honours it:

```vb
If optUseAssumptions Then
    idx = SearchAssumption(fileNameWithoutExtension)
    If idx >= 0 Then
        If optOverrideReality Then
            foundry  = arAssumptions(idx, 1)   ' assumption wins, metadata ignored
            designer = arAssumptions(idx, 2)
        Else
            If foundry  = "" Then foundry  = arAssumptions(idx, 1)   ' assumption only fills gaps
            If designer = "" Then designer = arAssumptions(idx, 2)
        End If
    End If
End If
```

i.e. with the box ticked, a font whose **file name matches a pattern in `Assumptions.txt`**
is filed by the assumption's foundry/designer *only*, and whatever foundry/designer the
font's own name table / vendor id / `Designers.txt` / `Foundries.txt` lookup produced is
discarded. (Fonts that match no assumption are still sorted by their metadata – there is
nothing else to sort them by.) Setting `optOverrideReality=True` in the config *did* take
effect in the sorting logic; it just was not visible because the checkbox was disabled.
This logic was left untouched.

### What was changed (`frmOptions`)
* Removed the unconditional `cbOverrideReality.Enabled = False`.
* Added `UpdateDependentControls()`:
  `cbOverrideReality.Enabled = cbUseAssumptions.Checked`
  (plus the renamer controls, see Bug 2). It is called from `frmOptions_Load` and from new
  `CheckedChanged` handlers wired to *Use Assumption* and *Use RedEar's Renamer*.
* The existing data binding persists the value to `optOverrideReality` when you press *Save*.
* Cosmetic: the label `"... override reallity"` (sic) was changed to **"... ignore metadata"**
  and a tooltip was added explaining exactly what it does. (Help-file anchor
  `frmOptions_cbOverrideReality` and the setting name are unchanged.)

**Status: fixed** (UI enable/disable + persistence; sorting logic verified to honour it).

---

## Bug 2 – "Use RedEar's Renamer" always greyed out / fonts always renamed

### What was found
* `cbRenamer`, `tbRenamer` and its *Browse...* button (`Button1`) were all created with
  `Enabled = False` and there was **no setting, no data binding and no code** in `Main`
  that referenced them. The feature was a UI stub the author never finished.
* The *Browse...* handler even had a copy/paste bug: it wrote the chosen path into
  `tbSound` (the completion-sound box) instead of `tbRenamer`.
* **FontOrg3.exe itself never renames font files and never launches FontRenamer.exe.**
  `PutOneFile` (TTF/OTF/FON) and `ProcessType1` build the destination as
  `<Destination>\<foundry|designer|family dirs>\<original file name>`; the only name
  changes the program ever makes are `(1)`, `(2)` … suffixes on a collision, and the
  `(Dup) ` / `(Inv) ` prefixes if you chose *Rename Duplicate/Invalid in Source Directory*.
  So if fonts come out of a FontOrg run with "pretty" names, that rename was done by
  something else (e.g. a FontRenamer run – FontRenamer rewrites names in place – or the
  files were already renamed when they went in). If you can reproduce a rename with the
  *original* EXE on a folder of known-cryptic file names, please attach the `FontOrg.log`
  so it can be traced.

### What was changed
* `My.MySettings`: two new user-scoped settings, `optRenamer` (Boolean, default `False`)
  and `strRenamer` (String, default `""`). Matching `<setting>` entries were added to
  `FontOrg3.exe.config`. (Like every other FontOrg setting the *live* values are written to
  `%LOCALAPPDATA%\<company>\FontOrg3.exe_Url_xxxx\3.15.4.7\user.config` when you press *Save*;
  the `.exe.config` only supplies defaults.)
* `frmOptions`:
  * `cbRenamer` is now enabled and data-bound to `optRenamer`; `tbRenamer` is data-bound
    to `strRenamer` (same `Binding(..., True, OnPropertyChanged)` pattern as the other boxes).
  * `tbRenamer` and *Browse...* are enabled only while *Use RedEar's Renamer* is ticked.
  * *Browse...* now fills `tbRenamer`, filters on `FontRenamer.exe`, and opens in FontOrg's
    own folder (where `FontRenamer.exe` ships in this repo) instead of `C:\`.
* `Main`: new `RunFontRenamer(enabled, exePath, sourceDir, status, log)` and a call to it in
  `doProcess`, immediately after the log files are opened and **before** the source folder
  is hashed/enumerated (so FontOrg then sees the renamed files). Behaviour:
  * `optRenamer = False` → nothing happens (same as before the patch).
  * `optRenamer = True` and the path exists → runs
    `"<path>\FontRenamer.exe" /r "<Source folder>"` and waits for it to finish
    (pumping the UI so FontOrg does not look hung). `/r` is FontRenamer's documented batch
    switch: *rename all fonts in the folder and its sub-folders, then exit*. It uses the
    options you have saved in FontRenamer itself. Start/exit code are written to `FontOrg.log`.
  * `optRenamer = True` but the path is empty/missing, or the process fails to start →
    a warning message box, a log line, and FontOrg continues **without** renaming.

**Status: fixed** as far as can be done in FontOrg3.exe: the checkbox is clickable and
persisted, the path is persisted, and the only renamer FontOrg knows about (external
FontRenamer.exe) is run only when the box is ticked. There was no internal renaming code
to gate.

---

## How to test on Windows 10

1. Download this branch as a zip:
   `https://codeload.github.com/BlohoJo/FontOrg-and-FontRenamer-Fixed/zip/refs/heads/fix/options-override-reality-and-renamer`
   (or use GitHub's *Code → Download ZIP* while the branch is selected) and unzip it.
2. Start `FontOrg3.exe`, open *Tools → Options*:
   * *... ignore metadata* should be greyed out until you tick *Use Assumption*, then
     become clickable. Tick it, *Save*, reopen Options → still ticked.
   * *Use RedEar's Renamer* should be clickable. Ticking it enables the path box and
     *Browse...*; pick `FontRenamer.exe` from the FontOrg folder; *Save*, reopen → kept.
3. Run FontOrg on a test folder of fonts with cryptic file names:
   * Renamer **unticked** → destination files keep their original names.
   * Renamer **ticked** → FontRenamer's window appears briefly, the source files are
     renamed first, then FontOrg files them under the new names. `FontOrg.log` shows
     `Running FontRenamer: ... /r "..."` and `FontRenamer finished with exit code 0`.
   * Renamer ticked but path wrong → warning box, run continues without renaming.
4. Put a line in `Assumptions.txt` for one of the test fonts with a deliberately wrong
   foundry/designer. With *Use Assumption* on and *ignore metadata* **off** the font should
   go where its metadata says (assumption only fills blanks); with *ignore metadata* **on**
   it should go to the assumption's foundry/designer, and `FontOrg.log` shows ` (assumed) `.

If something misbehaves, `FontOrg3.original.exe` is the untouched binary – rename it back
to `FontOrg3.exe` to revert.

## Reproducing the patch

```
cd patch-tools
dotnet build Helper/Helper.csproj   -c Release   # net40 class library; RunFontRenamer's body is transplanted from it
dotnet build Patcher/Patcher.csproj -c Release   # Mono.Cecil based IL patcher
dotnet Patcher/bin/Release/net8.0/Patcher.dll ../FontOrg3.original.exe Helper/bin/Release/net40/Helper.dll ../FontOrg3.exe
```
