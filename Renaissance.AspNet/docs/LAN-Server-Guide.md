# MedReach offline LAN server guide

Use this when the outreach site has no internet. One laptop runs MedReach; tablets connect to it over Wi-Fi.

There are two ways to run it. **MedReach Desktop** is the easy one, for any outreach laptop. The PowerShell scripts further down do the same on the computer that has the project folder.

## MedReach Desktop

Needs Windows 10 or 11 (64-bit) and about 2 GB of free space. 8 GB of memory is best.

**Install, once per laptop**

1. On the website, sign in as an administrator and open **Admin → Upload to cloud → Download for Windows**.
2. Open `MedReach-Setup.exe`. Windows may say it does not know the program: choose **More info → Run anyway**, then **Yes**.
3. Give the laptop a strong Windows password, and turn on **BitLocker** or **Device encryption** in Windows settings. It will hold patient records.
4. Always use the same Windows account. The records belong to it.

**Before a trip, with internet**

1. On the website, set the outreach to **Offline** and start it.
2. Open MedReach on the laptop. The first time, sign in with an administrator or M&E Officer account and type the outreach code, like `HIM2`. The password is used once and not kept.
3. Later, or after changing the setup online, use **Admin → Upload to cloud → Get outreach from cloud**.
4. Staff sign in with the same usernames and passwords as online.

**During the outreach**

- Keep MedReach open and the laptop plugged in. It does not go to sleep while MedReach is open.
- The bottom line shows the address for tablets and whether everything is sent: `All sent`, `No internet, 12 waiting`.
- Whenever there is internet, new and corrected records go to the website by themselves within about a minute. **Upload by hand** stays as a second way.
- Use one laptop for one outreach. Two laptops do not see each other's patients until both have sent.
- While an outreach runs, correct its records on the laptop, not on the website: a later correction on the laptop replaces the one online.
- Use **Admin → Backup** every evening if there was no internet that day, and copy the file to a USB stick kept apart from the laptop.

**Lost or stolen laptop**

On the website, open **Admin → Field devices** and block the computer. It can no longer send or receive anything. The records already on it are protected only by its Windows password and encryption.

**Updates**

When a newer version exists, the bottom line shows **Update to version …**. Update before a trip, not during one.

---

# With the PowerShell scripts

MedReach runs as normal programs in PowerShell windows. It does not need Cursor or Docker. Close MedReach Desktop first if it is open on the same computer.

Project folder: `C:\Users\ADMIN\Downloads\renaissance-plugin\Renaissance.AspNet`

## One-time setup (do once per laptop)

### Step 1. Set the Wi-Fi to Private

Windows blocks tablets from connecting on a "Public" network.

1. Open **Settings → Network & internet → Wi-Fi**.
2. Click the Wi-Fi network you are connected to.
3. Under **Network profile type**, choose **Private network**.

Repeat this for any new Wi-Fi or travel router you use at an outreach.

### Step 2. Open the firewall (Administrator)

1. Press the Windows key and type `PowerShell`.
2. Right-click **Windows PowerShell** and choose **Run as administrator**, then click **Yes**.
3. Run:

   ```powershell
   cd C:\Users\ADMIN\Downloads\renaissance-plugin\Renaissance.AspNet
   .\start-lan.ps1 -ConfigureFirewall
   ```

This opens ports 5121 (Field), 5280 (API), 5281 (Web) and 5353 (so tablets can find the laptop) for private networks, then starts MedReach. If you did this before the tablets could find the laptop by themselves, run it once more.

### Step 3. Stop the laptop from sleeping

**Settings → System → Power** → set "When plugged in, put my device to sleep after" to **Never**.

## Before each outreach trip (needs internet)

Set up the outreach online first (**Care programs → Set up an outreach**). On the last step choose **Offline**, then start it. You can change this later with **Manage** on the outreach. Then copy your organization's latest users, programs, medicines, stock and settings from the cloud to the laptop:

```powershell
cd C:\Users\ADMIN\Downloads\renaissance-plugin\Renaissance.AspNet
.\prepare-lan.ps1 -OrganizationCode medreach
```

- Without `-OrganizationCode` it copies ECEWS.
- It only reads from the cloud. It is safe to run again; numbers and cards already used on the laptop are kept.
- Users sign in on the laptop with the same organization code, usernames and passwords as online.
- While a MedReach outreach is set to Offline, the online site does not register patients for it. For other organizations, do not register patients for the same programs in the cloud while the laptop is out.

## Every outreach day

### Start the server

1. Connect the laptop to the outreach Wi-Fi (or turn on the travel router).
2. Open a normal PowerShell (no Administrator needed).
3. Run:

   ```powershell
   cd C:\Users\ADMIN\Downloads\renaissance-plugin\Renaissance.AspNet
   .\start-lan.ps1
   ```

4. Three windows open: **API**, **Web** and **Field**. Leave them open all day.
5. The script prints the addresses to use, for example:

   ```
   Field:  http://medreach.local:5121   (or http://192.168.5.10:5121)
   Web:    http://medreach.local:5281   (or http://192.168.5.10:5281)
   ```

   The name stays the same on every Wi-Fi. The number can change.

### Connect the tablets

1. Join the tablet to the same Wi-Fi as the laptop.
2. Open Chrome and go to `http://medreach.local:5121`, or open MedReach Field if it was opened on this tablet before.
3. Sign in with your organization code, your username with the outreach code after it (for example `amina@HIM2`), and your password.

The tablet finds the laptop by itself; nobody types an address. How it works: the laptop announces the names `medreach.local`
and `medreach-<outreach code>.local` on the Wi-Fi. At sign-in the tablet reads the code after the @ in the username:

| The outreach is | What the tablet does |
| --- | --- |
| Online, and there is internet | Uses the online server. Records reach the cloud as they are saved. |
| Offline | Looks for the laptop that announces the same code, even if the Wi-Fi has internet. |
| Any, and there is no internet | Looks for the laptop that announces the same code. |

A laptop for another outreach is refused, and the message says which outreach it is for. The laptop announces the outreaches that
are set to Offline; if none is, it announces every running one. If two outreach laptops share a Wi-Fi, start each one for its own
outreach: `.\start-lan.ps1 -Outreach HIM2`.

If the tablet was last used on the online app, Chrome asks once to let MedReach reach devices on the local network. Choose **Allow**.
This needs an up-to-date Chrome.

### Stop the server

Close the API, Web and Field windows.

## After each outreach trip (needs internet)

1. Keep the LAN server running (`.\start-lan.ps1`), or start it again on the same laptop.
2. On the laptop Web UI, open **Administration → Upload to cloud** (`http://localhost:5281/admin/upload-cloud`).
3. Sign in to the form with your **cloud** ECEWS account (organization `ecews`, same password as online).
4. Click **Upload to cloud** and keep the page open until the waiting count is 0.
5. Patient numbers from the trip stay the same in the cloud (for example `URUK-0007`).

Notes:
- Records captured on tablets are uploaded. For MedReach, so is everything typed into the laptop's own Web pages: patients, triage,
  laboratory, consultation, pharmacy, dental, eye, ancillary and the other service points. Practice records typed there are uploaded too.
- If a visit is corrected or deleted on the laptop after it was uploaded, upload again and the online copy is brought up to date.
  A dental record deleted after its upload stays online; delete it there. After the upload, make corrections in one place only: the last upload from the laptop wins.
- The laptop is approved online by itself when an administrator uploads. Tablets are approved online under **Administration → Field devices**.
- After the upload, set the outreach to Online if you want to register more of its patients on the online site.

## Troubleshooting

| Problem | Check |
| --- | --- |
| Tablet cannot open the page | Same Wi-Fi? Wi-Fi set to Private (Step 1)? Firewall step done (Step 2)? Using the address the script printed today? |
| "SQL Server Express is not running" | Run `Start-Service 'MSSQL$SQLEXPRESS'` in an Administrator PowerShell. |
| Tablet says "No server was found" | Same Wi-Fi? Laptop on and `start-lan.ps1` running? Firewall step done again (Step 2)? Some guest Wi-Fi networks stop devices seeing each other; use a travel router or hotspot. As a last resort, tap **Type an address instead** on the sign-in page. |
| "There is no outreach with the code" | The outreach was not started online, or `prepare-lan.ps1` was not run after it was set up. |
| "This Wi-Fi's outreach computer is for HIM, not HIM2" | The tablet is on another outreach's Wi-Fi, the code after the @ is wrong, or the laptop was copied before HIM2 was set to Offline. Run `prepare-lan.ps1` again. |
| "is an offline outreach, and its computer was not found" | Join the outreach Wi-Fi and check the laptop. If the place has internet after all, set the outreach to Online under Care programs. |
| Login fails with `ecews` | Run `.\prepare-lan.ps1` while online. A password changed online only reaches the laptop after that. |
| Address keeps changing | Use a travel router and reserve a fixed IP for the laptop in its settings. |

## Progress log

| Date | Step | Result |
| --- | --- | --- |
| 2026-12-05 | Database `MedReachLan` created, server mode tested on this laptop | Done |
| 2026-12-05 | Step 1: Wi-Fi set to Private (network "TECNO SPARK 20 653", phone hotspot) | Done |
| 2026-12-05 | Step 2: Firewall opened (5121, 5280, 5281 on Private) and server started at `http://10.97.236.209:5121` | Done |
| 2026-12-05 | Step 3: Sleep disabled (plugged in: Never) | Done |
| 2026-12-05 | Step 4: First tablet connected and signed in (`medreach` / `clinician`) | Done |
| 2026-12-05 | Step 5: `prepare-lan.ps1` copied ECEWS (8 users, 5 programs, facility "Uruk Uso Health Outreach"); `ecews` login works on the laptop | Done |
| 2026-12-05 | Tablet signed in as `ecews` over the hotspot | Done |
| 2026-12-07 | Upload to cloud verified: Field push queues outbox; upload clears queue; forwarded patient numbers (e.g. URUK-0050) are kept | Done |
