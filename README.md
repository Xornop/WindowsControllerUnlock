# Controller Unlock

Unlock your Windows PC with a button combo on a game controller, with no
typing on the lock screen.

It is handy when you use the PC from the couch or stream it to another device
(for example with Sunshine and Moonlight, Steam Link or Parsec) and only have
a controller in your hands. Any controller that Windows sees as an XInput
(Xbox-style) controller works, whether it is plugged in, wireless or passed
through by a streaming app.

Controller Unlock is a **Windows Credential Provider**: a DLL that the Windows
lock and sign-in screen loads. On that screen it reads the controller. If you
press the right sequence of buttons within 10 seconds, it hands your stored
password to Windows and you are signed in or unlocked.

Optionally, the **auto-lock** app locks the PC again once the controller has
been gone for a while, for example when your stream ends.

## Requirements

- Windows 10 or 11, 64-bit
- An XInput controller (Xbox controllers, and most others in XInput mode)
- A Windows account with a password. For a Microsoft account this is the
  Microsoft account password, not your PIN.
- Administrator rights to install

## Installation

1. Download `ControllerUnlock-Setup-<version>.exe` from the
   [Releases](../../releases) page and run it. It asks for administrator
   rights. Windows SmartScreen may warn because the installer isn't signed:
   choose **More info** > **Run anyway**.
2. At the end, leave **Open Controller Unlock Settings** ticked (or start
   **Controller Unlock Settings** from the Start menu later). With a
   controller connected:
   - check the domain and username, and enter your password;
   - click **Record new combo**, press your buttons, then press them again to
     confirm;
   - choose when auto-lock should start (see below);
   - click **Save**.
3. Lock the PC (Win+L). The lock screen shows a **Controller Unlock** tile.
   Press your combo and the PC unlocks.

Installing over an older **Moonlight Unlock** (the previous name) removes it
first. Its stored password is deleted, so set your password and combo again.

To uninstall, use **Settings > Apps > Installed apps > Controller Unlock**.
This also deletes your stored password from `C:\ProgramData\ControllerUnlock`.

## Settings

**Controller Unlock Settings** (Start menu) asks for administrator rights,
because it writes the protected file that holds your password.

| Section | What you can set |
|---|---|
| Status | Whether the lock screen tile is installed, whether auto-lock is running (with Start/Stop), and live controller input. |
| Windows account | Domain, username and password. Leave the password empty to keep the current one. |
| Button combo | Length (4 to 16 buttons) and a new combo. **Show buttons** reveals the current combo. |
| Auto-lock | When the auto-lock app starts, and how many seconds without a controller before it locks. |

**Remove stored password** deletes the stored password and combo.

### Auto-lock

After an unlock with the combo, the auto-lock app (**Controller Unlock**, a
shield icon in the notification area) locks the PC once no controller has been
connected for the chosen number of seconds (default 10). It does nothing after
a normal sign-in with your password or PIN. Right-click the icon to open the
settings or exit.

Choose when it starts:

- **Click to launch** (default): it only runs when you start **Controller
  Unlock** from the Start menu.
- **Start at sign-in**: it starts every time you sign in to Windows.
- **Start when a Sunshine stream starts**: Controller Unlock adds a *global
  prep command* to Sunshine's settings (`sunshine.conf`), so Sunshine starts
  it with every stream. Saving offers to restart Sunshine so the change takes
  effect. A backup of the original file is kept as
  `sunshine.conf.controllerunlock.bak`. Only shown when Sunshine is installed
  in `C:\Program Files\Sunshine`.

## How it works

| Part | What it does |
|---|---|
| `ControllerUnlockCP.dll` | Credential provider that Windows (LogonUI) loads as SYSTEM. Recognises the combo and passes on the stored credentials. |
| `ControllerUnlockSettings.exe` | Settings app. Stores domain, user, password and combo encrypted in `C:\ProgramData\ControllerUnlock\secret.bin` (DPAPI, machine scope), and the other options in `settings.json`. |
| `ControllerUnlock.exe` | Auto-lock app in the notification area; runs as you. |
| `install.ps1` / `uninstall.ps1` | Register or remove the credential provider and the sign-in task. The installer runs these for you. |

Log files:
- `C:\ProgramData\ControllerUnlock\cp.log` (credential provider)
- `%LOCALAPPDATA%\ControllerUnlock\watcher.log` (auto-lock)

## Security

- **Anyone with the combo and a controller gets in.** The DLL can't tell who
  is holding the controller. Someone with physical access who knows the combo
  can unlock the PC. Use a long combo, and don't use this on a PC that others
  can physically reach if that is a concern.
- There is no limit on attempts. With 8 buttons there are so many possible
  combos that guessing isn't feasible; with 4 it is.
- Your password is encrypted with DPAPI in machine scope. Any process on the PC
  can decrypt that, so the protection comes from file permissions: only SYSTEM
  and Administrators can read `secret.bin`. The installer locks down the folder
  and refuses a folder created by another user.
- Administrators of the PC can read your password.

## Emergency route

If the sign-in screen stops working, start Windows in **Safe Mode**: it doesn't
load third-party credential providers. Then uninstall Controller Unlock, or
delete the registry key
`HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Authentication\Credential Providers\{1F2375E8-1F16-4704-8941-CD550E534686}`.

## Manual installation (zip)

Prefer not to use the installer? Download `ControllerUnlock-<version>.zip`,
extract it to a permanent folder (the auto-lock task points there) and run in
an administrator PowerShell in that folder:

```powershell
powershell -ExecutionPolicy Bypass -File .\install.ps1
```

Then start `ControllerUnlockSettings.exe`. To remove it, run `uninstall.ps1`
as administrator; your data stays in `C:\ProgramData\ControllerUnlock`.

## Building

GitHub Actions builds everything on every push; you'll find the installer and
the zip as the `ControllerUnlock` artifact of the run. Locally, with Visual
Studio (C++ and .NET desktop workloads):

```powershell
cmake -B build -A x64
cmake --build build --config Release
dotnet build watcher\ControllerUnlock.csproj -c Release -o build\apps
dotnet build settings\ControllerUnlockSettings.csproj -c Release -o build\apps
```

The installer is built with [Inno Setup](https://jrsoftware.org/isinfo.php):
`ISCC /DAppVersion=1.1.0 installer\ControllerUnlock.iss`.

To make a release, set the new version in the `VERSION` file (for example
`1.1.1`) and push or merge that to `main`. The workflow then creates release
`v1.1.1` with the installer and the zip attached.
