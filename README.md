# DeskBondhu

A free remote desktop app for Windows 10 and 11. You can see and control a friend's PC after they accept your request. Until version 0.2.2 it was called RemoteSoft.

**C#, .NET 10, WPF, WebRTC, Supabase (PostgreSQL, Auth, Realtime, Edge Functions)**

<p>
  <img src="docs/images/sign-in.png" alt="The sign-in page with email, password and a Create account link" width="270">
  <img src="docs/images/create-account.png" alt="The Create Account page with email, password and confirm password" width="270">
  <img src="docs/images/main-window.png" alt="The main window with this PC's 9-digit address and a box to connect to another PC" width="270">
</p>

The other person gets this question first:

<img src="docs/images/request.png" alt="The dialog that asks a person to accept or reject a control request" width="380">

A shared PC shows a thin red line and this tab at the top of its screen:

<img src="docs/images/sharing-tab.png" alt="A small red tab with a Stop sharing button" width="160">

## Download

**[Download DeskBondhu for Windows](https://github.com/minhajul74/DeskBondhu/releases/latest/download/DeskBondhu-Setup.exe)** (64-bit Windows 10 or 11)

Open the file and press **Install**. After that, open DeskBondhu from its icon on the desktop or in the Start menu. No administrator password is needed. Only use the file from this page or from [deskbondhu.com](https://deskbondhu.com). DeskBondhu is not signed yet, so Windows may show "Windows protected your PC". If the file came from here, choose **More info**, then **Run anyway**. Both PCs need DeskBondhu and an account each.

When a new version is out, DeskBondhu shows **New version available**. Press **Update** to install it. Your sign-in and address stay the same.

To remove DeskBondhu, open Windows **Settings**, then **Apps**. Your sign-in and address stay in `%LOCALAPPDATA%\DeskBondhu` in case you install it again. Delete that folder to remove them too.

## What it does

- Anyone can create an account in the app with an email address and a password.
- Every PC gets a permanent 9-digit address.
- Each request must be accepted on the other PC. There is no unattended access.
- **Stop sharing** on the red tab ends the session at once.
- The screen, mouse and keyboard data is encrypted and never goes through the database.
- Text copied on your PC can be pasted on the other PC. Files and pictures cannot.
- Each user can control other PCs for two hours a day, with a countdown during the session. Sharing your own screen does not use this time.
- There are no ads, and no file transfer, chat or recording.

## How it is built

| Part | How it works |
| --- | --- |
| Desktop app | WPF on .NET 10, with an Inno Setup installer and updates from GitHub releases |
| Screen and input | WebRTC through Microsoft Edge WebView2, with a Cloudflare TURN relay for networks that block direct connections |
| Accounts and requests | Supabase Auth, PostgreSQL functions with row level security and rate limits, and Realtime notifications |
| Permission | Each request has its own signing keys. The shared PC checks the signature before it shares anything, so changing the database to "accepted" is not enough |
| Tests | xUnit for the C# code, and SQL tests for the database functions |

[docs/architecture.md](docs/architecture.md) explains the design and the security rules. [CHANGELOG.md](CHANGELOG.md) lists what changed in each version.

## Your account

**Create an account**

1. Start DeskBondhu and press **Create account** at the bottom of the sign-in page.
2. Type your email address, a password of at least 8 characters, and the same password again.
3. Press **Create Account**. You are signed in at once, and the app shows this PC's 9-digit address.

Each email address can have one account. No confirmation email is sent.

**Sign in**

Type the same email address and password and press **Sign In**. DeskBondhu keeps you signed in on that PC until you press **Sign out**. The eye button shows the password you typed.

**Forgot password?**

Passwords cannot be reset. The link shows a note that asks you to create a new account with another Gmail address. The new account gets a new 9-digit address, so share that one with your friends.

DeskBondhu does not check who owns an email address. Before you accept a request, make sure it comes from the person you expect.

## Using it

1. Both people start DeskBondhu and sign in.
2. The person who needs help reads out the address shown in the app.
3. The helper types it under **Control another PC** and presses **Connect**.
4. The other person presses **Accept**.
5. Either person can end the session with **Stop sharing** or **Disconnect**.

DeskBondhu must be open on both PCs. On a PC with several screens, only the main one is shared.

While the viewing window is in front, all keys go to the other PC, including PrtSc, the Windows key and Alt+Tab. To type on your own PC again, minimize the viewer with the mouse or click another window. Ctrl+Alt+Del and Windows+L always stay on your PC.

To paste text from your PC, copy it, click the shared picture and press Ctrl+V. The limit is 50,000 characters. Pasting from a right-click menu does not work, and text copied on the other PC does not come back to yours.

### Installing programs on the other PC

Installers can only be controlled when DeskBondhu runs as administrator on that PC. The person there can allow this:

1. Before the session, they press **Allow installs on this PC** in DeskBondhu and answer Windows' question with **Yes**.
2. DeskBondhu restarts as administrator until it is closed. The request dialog then warns that the other person can install programs and change Windows settings.

The person at that PC still has to answer Windows' own permission (UAC) prompts. Until then the picture stops and the viewer shows a message.

## Status

Early version, tested on Windows 10 and 11. These parts were tested between two separate PCs with the live Supabase project: connecting, mouse and keyboard, pasting text, installing a program with **Allow installs on this PC**, and the daily limit.

The relay stop at 800 GB has not been tested on the live service, only on one PC with stand-ins.

## Setup for developers

You need Windows, the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), a free [Supabase](https://supabase.com) project, and the [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) (already part of Windows 11).

1. In the Supabase SQL Editor, run each file in `supabase/migrations` once, in order of file name.
2. Copy `src/DeskBondhu.App/appsettings.example.json` to `appsettings.Local.json` in the same folder. Fill in the Project URL and the **publishable** key. Git ignores this file. Never use a secret or service-role key; the app refuses them.
3. In the Supabase dashboard, open **Authentication**, then **Sign In / Providers**, then **Email**, and turn **Confirm email** off.
4. Run:

```powershell
dotnet test
dotnet run --project src/DeskBondhu.App
```

To test with two accounts on one PC, start a second debug copy with its own sign-in and address:

```powershell
$env:DESKBONDHU_PROFILE = 'second'; dotnet run --project src/DeskBondhu.App
```

`supabase/tests` holds the database checks. Run them only on a throwaway local PostgreSQL, never on the live project.

## Making a release

1. Raise `Version` in `src/DeskBondhu.App/DeskBondhu.App.csproj` and run `dotnet test`.
2. Build `DeskBondhu-Setup.exe`. It works on PCs without .NET:

```powershell
dotnet publish src/DeskBondhu.App -c Release -r win-x64 -p:DebugType=none -o publish/release
```

3. On GitHub, open **Releases**, choose **Draft a new release**, create a tag with the same version, such as `v0.3.0`, attach `DeskBondhu-Setup.exe` from `publish/release` and publish.

Installed copies look for a newer release each time they start, so keep the file name and the tag format.

The setup file contains your `appsettings.Local.json`, so anyone who has it can read the Project URL and publishable key. Both are meant to be public. The database rules protect the data.

The app is not code-signed. On Windows 11 PCs with [Smart App Control](https://support.microsoft.com/windows/smart-app-control-faq-285ea03d-fa88-4d56-882e-6698afdb7003) turned on, Windows can block it completely. Only signing it would fix that.

If DeskBondhu closes because of an unexpected error, it shows a message and writes `%LOCALAPPDATA%\DeskBondhu\error.log`.

## Connections and the relay

DeskBondhu first tries a direct connection. Some networks block this, such as mobile networks and office firewalls. A relay (TURN) server then passes the encrypted traffic on without being able to read it. Without a relay, those sessions end with an error message.

To set up the relay:

1. Create a TURN key on the [Cloudflare TURN page](https://dash.cloudflare.com/?to=/:account/realtime/turn). Cloudflare lists [1,000 GB a month free, then $0.05 per GB](https://developers.cloudflare.com/realtime/sfu/platform/pricing/), and may ask for a payment method.
2. In the Supabase dashboard, save the key under **Edge Functions**, **Secrets**, as `CF_TURN_KEY_ID` and `CF_TURN_KEY_SECRET`. Never put them in the app or this repository.
3. Create a Cloudflare API token with only **Account Analytics: Read**, and save it as `CF_ANALYTICS_TOKEN`. Save your Cloudflare account ID as `CF_ACCOUNT_ID`. The function uses them to read the month's relay traffic.
4. Under **Edge Functions**, deploy a function named `ice-servers` with the code in `supabase/functions/ice-servers/index.ts`. Keep **Verify JWT** on.

The function gives relay passwords only to the two PCs of an accepted request. They expire when that day's two hours are used up.

After 800 GB in a month the function gives out no more relay passwords, to stay inside the free 1,000 GB. This is not a hard limit, because passwords that were already given out keep working until they expire.

`%LOCALAPPDATA%\DeskBondhu\session.log` records how each session tried to connect, without names or addresses.

## Free hosting limits

Checked in December 2026. See [Supabase pricing](https://supabase.com/pricing) for current numbers.

- A free project is paused after about a week without use. Nobody can sign in until you resume it in the dashboard.
- [200 live connections](https://supabase.com/docs/guides/realtime/limits) at once. Each open app uses one.
- [Built-in email](https://supabase.com/docs/guides/auth/auth-smtp) only reaches members of your Supabase team, which is why **Confirm email** is turned off in the setup.
