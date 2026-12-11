# AgriMunim 1.0.0 - install sheet for the shop PC

Print this page and carry it on the pen drive with the setup file.

## What to carry

| # | Item | Size |
|---|------|------|
| 1 | `AgriMunim-1.0.0-Setup.exe` | 75 MB |

That is all. The .NET runtime is inside the file, so the shop PC needs no other
install and no internet.

## On the shop PC

1. **Copy the setup exe** from the pen drive to the shop PC (Desktop is fine).
2. **Double-click it.** If Windows says "Windows protected your PC", click **More info**
   then **Run anyway** (the file is not code-signed).
3. **It installs itself.** The app copies itself to
   `C:\Users\<owner>\AppData\Local\Programs\AgriMunim`, puts an **AgriMunim** shortcut
   on the desktop and in the Start menu, and opens. Nothing else to click or choose.
4. **Activation window.** It shows the PC's **Machine ID** (like `9A3F21C7-5B0D4E8F`).
   The owner sends you that ID (photo or WhatsApp - the Copy button copies it).
   You generate the key on your own PC:

       python tools/keygen.py 9A3F21C7-5B0D4E8F

   and send back the printed key. The owner pastes it and clicks **Activate**.
   The app remembers it; this happens once per PC.
5. **Fill the setup wizard** (shows once):
   - shop name, owner name, mobile number
   - village / town, PIN code, shop address
   - GSTIN (optional, format is checked only)
   - state, financial year
   - invoice number prefix (e.g. `INV`), invoice paper size
   - application language and invoice language
   - owner PIN (optional, 4 to 6 digits)
6. **Set the printer.** In Windows Settings, set the shop printer as default. Invoice and
   voucher printing use the Windows print dialog.
7. **Take the first backup.** Open the app's Backup screen and save the backup file on the
   pen drive. Repeat every day - that encrypted file is the only safety net.

## Why a copied setup file is useless elsewhere

The setup exe can be copied freely, but it will only work on a PC whose Machine ID you
gave a key for. On any other PC the activation window shows a different Machine ID, and
the key you issued does not match it. The stored key
(`%LOCALAPPDATA%\AgriMunim\license.dat`) is checked against the machine on every start,
so copying that file to another PC does not help either.

If the shop PC is replaced or Windows is reinstalled, the Machine ID changes: send the new
ID for a fresh key. To reinstall on the *same* PC, just run the setup exe again - the
existing key keeps working.

## Tell the owner

- All shop data is in `%LOCALAPPDATA%\AgriMunim\agrimunim.db`, one set per Windows user.
  If the PC has two Windows logins, each one has separate shop data.
- Running the setup exe again with a newer version never deletes data.
- No internet is needed for billing, stock, udhaar, reports or printing.
- To remove the app: Windows Settings > Apps > AgriMunim > Uninstall. That removes the
  program only; shop data and the activation stay, so reinstalling keeps working.

## If something goes wrong

| Symptom | Fix |
|---------|-----|
| "Windows protected your PC" | More info, then Run anyway. |
| Antivirus blocks the exe | Add it to the antivirus exclusions. |
| Activation window says the key is not valid | The key was made for a different Machine ID; re-read the ID on that window and generate a new key. |
| "AgriMunim could not open its local database" | Close the app, check the folder is not read-only, start again. Nothing was changed. |
| App behaves oddly | Close it and start it from the desktop shortcut, not from the pen drive. |
| Need to see what happened | Log files: `%LOCALAPPDATA%\AgriMunim\logs\agrimunim-YYYY-MM-DD.log` |

## Moving data from a test PC to the shop PC

Backup on the test PC (Backup screen), copy the backup file across, then Restore it on the
shop PC instead of filling the setup wizard.
