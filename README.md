# RemoteSoft

A small, free remote desktop app for Windows 10 and 11. See and control a friend's PC, only after they accept.

**C#, .NET 10, WPF, WebRTC, Supabase (PostgreSQL, Auth, Realtime, Edge Functions)**

<p>
  <img src="docs/images/sign-in.png" alt="The sign-in page with email, password and a Create account link" width="270">
  <img src="docs/images/create-account.png" alt="The Create Account page with email, password and confirm password" width="270">
  <img src="docs/images/main-window.png" alt="The main window with this PC's 9-digit address and a box to connect to another PC" width="270">
</p>

The other person always decides:

<img src="docs/images/request.png" alt="The dialog that asks a person to accept or reject a control request" width="380">

While a PC is shared, this tab stays at the top of its screen, under a thin red line:

<img src="docs/images/sharing-tab.png" alt="A small red tab with a Stop sharing button" width="160">

## What it does

- Anyone can create an account in the app with an email address and a password.
- Every PC gets a permanent 9-digit address.
- Each request must be accepted on the other PC. There is no unattended access.
- **Stop sharing** on the red tab ends the session at once.
- Screen, mouse and keyboard travel encrypted between the two PCs, not through the database.
- Text copied on your PC can be pasted on the other PC. Files and pictures cannot.
- Each user can control other PCs for two hours a day. Sharing your own screen does not use this time.
- No ads, waiting time, file transfer, chat or recording.

## How it is built

| Part | How it works |
| --- | --- |
| Desktop app | WPF on .NET 10, released as one exe that needs no installation |
| Screen and input | WebRTC through Microsoft Edge WebView2, with a Cloudflare TURN relay for networks that block direct connections |
| Accounts and requests | Supabase Auth, PostgreSQL functions with row level security and rate limits, and Realtime notifications |
| Permission | Each accepted request gets its own signing keys. The PC being controlled checks the signature before it shares anything, so changing the database to "accepted" is not enough |
| Tests | xUnit tests for the C# rules, and SQL tests for the database functions |

[docs/architecture.md](docs/architecture.md) explains the design, the security rules and their limits.

## Your account

**Create an account**

1. Start RemoteSoft and press **Create account** at the bottom of the sign-in page.
2. Type your email address, a password of at least 8 characters, and the same password again.
3. Press **Create Account**. You are signed in at once, and the app shows this PC's 9-digit address.

Each email address can have one account. No confirmation email is sent.

**Sign in**

Type the same email address and password and press **Sign In**. RemoteSoft keeps you signed in on that PC until you press **Sign out**. The eye button shows the password you typed.

**Forgot password?**

A password cannot be reset or recovered. **Forgot password?** only shows a note that asks you to create a new account with another Gmail address. A new account also gets a new 9-digit address, so give that one to your friends.

RemoteSoft does not check that an email address belongs to the person who typed it. Before accepting a request, make sure it really comes from the person you expect.

## Using it

1. Both people start RemoteSoft and sign in.
2. The person who needs help reads out the address shown in the app.
3. The helper types it under **Control another PC** and presses **Connect**.
4. The other person presses **Accept**.
5. Either person can end the session with **Stop sharing** or **Disconnect**.

RemoteSoft must be open on both PCs.

While the viewing window is in front, all keys go to the other PC, including PrtSc, the Windows key and Alt+Tab. Click a window on your own PC, such as one on a second screen, or use the mouse to minimize the viewer, to type on your PC again. Windows keeps Ctrl+Alt+Del and Windows+L for itself. A screenshot taken this way stays on the other PC.

To paste text from your PC, copy it as usual, click the shared picture and press Ctrl+V. The text goes to the other PC's clipboard at that moment, up to 50,000 characters. The paste command in a right-click menu does not fetch it. Text copied on the other PC does not come back to yours.

### Installing programs on the other PC

Windows lets only administrator programs control installers and other administrator windows. The person at that PC can allow this:

1. Before the session, they press **Allow installs on this PC** in RemoteSoft and answer Windows' question with **Yes**.
2. RemoteSoft restarts as administrator until it is closed. The request dialog then warns that the other person can install programs and change Windows settings.

Windows' own permission (UAC) prompts still have to be answered by the person at that PC. The picture waits meanwhile, and the viewer sees a message about it. RemoteSoft does not turn these prompts off.

## Status

Early version. Screen sharing, mouse, keyboard and Stop were tested between two app panels on one Windows 11 PC, with a stand-in for the Supabase server. Two separate PCs have also connected through a live Supabase project with the relay set up, with working mouse and keyboard. Creating an account with a new Gmail address and signing in with it also works on a live project.

Version 0.2.0 adds the two-hour daily limit and the 800 GB relay limit. **These limits are not live yet:** the live database and relay function have not been updated, and version 0.2.0 needs that update to hold a session. The limits were tested on one PC with a local PostgreSQL and stand-ins for Supabase and Cloudflare.

**Not yet tested:**

- pasting text between two separate PCs (each side was tested on one PC)
- controlling an installer with **Allow installs on this PC**
- Windows 10

## Setup for developers

You need Windows, the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), a free [Supabase](https://supabase.com) project, and the [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) (already part of Windows 11).

1. In the Supabase SQL Editor, run each file in `supabase/migrations` once, in order of file name.
2. Copy `src/RemoteSoft.App/appsettings.example.json` to `appsettings.Local.json` in the same folder. Fill in the Project URL and the **publishable** key. Git ignores this file. Never use a secret or service-role key; the app refuses them.
3. In the Supabase dashboard, open **Authentication**, then **Sign In / Providers**, then **Email**, and turn **Confirm email** off.
4. Run:

```powershell
dotnet test
dotnet run --project src/RemoteSoft.App
```

To test with two accounts on one PC, start a second debug copy with its own sign-in and address:

```powershell
$env:REMOTESOFT_PROFILE = 'second'; dotnet run --project src/RemoteSoft.App
```

`supabase/tests` holds the database checks. Run them only on a throwaway local PostgreSQL, never on the live project.

## Making a release

1. Raise `Version` in `src/RemoteSoft.App/RemoteSoft.App.csproj` and run `dotnet test`.
2. Build one `RemoteSoft.exe` that runs without installing .NET:

```powershell
dotnet publish src/RemoteSoft.App -c Release -r win-x64 -p:DebugType=none -o publish/release
```

3. Zip it:

```powershell
Compress-Archive publish/release/RemoteSoft.exe publish/RemoteSoft-win-x64.zip -Force
```

4. On GitHub, open **Releases**, choose **Draft a new release**, create a tag such as `v0.1.0`, attach the zip and publish.

The exe contains your `appsettings.Local.json`, so everyone who has it can see the Project URL and publishable key. These are made to be public; the database rules protect the data.

Friends need 64-bit Windows 10 or 11. They unzip the file and start `RemoteSoft.exe`; nothing is installed. The app is not code-signed, which has two effects:

- SmartScreen may show "Windows protected your PC". **More info**, then **Run anyway** starts the app.
- On Windows 11 PCs with [Smart App Control](https://support.microsoft.com/windows/smart-app-control-faq-285ea03d-fa88-4d56-882e-6698afdb7003) turned on, Windows can block the app with no way to allow just this one. The lasting fix is to sign the app.

If RemoteSoft closes because of an unexpected error, it shows a message and writes `%LOCALAPPDATA%\RemoteSoft\error.log`.

## Connections and the relay

RemoteSoft first looks for a direct route between the PCs. Many networks block this, for example mobile networks, office firewalls, and providers that share public addresses among customers. A relay (TURN) server then passes the encrypted traffic on. It cannot see the screen. Without a relay, such sessions end with a message that says so.

To set up the relay:

1. Create a TURN key on the [Cloudflare TURN page](https://dash.cloudflare.com/?to=/:account/realtime/turn). Cloudflare lists [1,000 GB a month free, then $0.05 per GB](https://developers.cloudflare.com/realtime/sfu/platform/pricing/), and may ask for a payment method.
2. In the Supabase dashboard, save the key under **Edge Functions**, **Secrets**, as `CF_TURN_KEY_ID` and `CF_TURN_KEY_SECRET`. Never put them in the app or this repository.
3. Create a Cloudflare API token with only **Account Analytics: Read**, and save it as `CF_ANALYTICS_TOKEN`. Save your Cloudflare account ID as `CF_ACCOUNT_ID`. The function uses them to read the month's relay traffic.
4. Under **Edge Functions**, deploy a function named `ice-servers` with the code in `supabase/functions/ice-servers/index.ts`. Keep **Verify JWT** on.

The function gives relay passwords only to the two PCs of an accepted request. They expire when that day's two hours are used up.

At 800 GB in a month the function stops giving out relay passwords, and the app says so when two networks need the relay. This keeps normal use inside the free 1,000 GB, but it is not a hard cap: Cloudflare has none, and a changed app could send more on passwords it already has.

`%LOCALAPPDATA%\RemoteSoft\session.log` records how each session tried to connect, without names or addresses.

With several screens, RemoteSoft shares the main one. The others cannot be seen or controlled.

## Free hosting limits

Checked in December 2026. See [Supabase pricing](https://supabase.com/pricing) for current numbers.

- A free project is paused after about a week without use. Nobody can sign in until you resume it in the dashboard.
- [200 live connections](https://supabase.com/docs/guides/realtime/limits) at once. Each open app uses one.
- [Built-in email](https://supabase.com/docs/guides/auth/auth-smtp) only reaches members of your Supabase team, which is why **Confirm email** is turned off in the setup.
