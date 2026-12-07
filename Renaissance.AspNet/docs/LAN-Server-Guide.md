# MedReach offline LAN server guide

Use this when the outreach site has no internet. One laptop runs MedReach; tablets connect to it over Wi-Fi.

MedReach runs as normal programs in PowerShell windows. It does not need Cursor or Docker.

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

This opens ports 5121 (Field), 5280 (API) and 5281 (Web) for private networks, then starts MedReach.

### Step 3. Stop the laptop from sleeping

**Settings → System → Power** → set "When plugged in, put my device to sleep after" to **Never**.

## Before each outreach trip (needs internet)

Copy your organization's latest users, programs and settings from the cloud to the laptop:

```powershell
cd C:\Users\ADMIN\Downloads\renaissance-plugin\Renaissance.AspNet
.\prepare-lan.ps1
```

- It copies ECEWS by default. For another organization: `.\prepare-lan.ps1 -OrganizationCode <code>`.
- It only reads from the cloud. It is safe to run again; numbers and cards already used on the laptop are kept.
- Users sign in on the laptop with the same organization code, usernames and passwords as online.
- While the laptop is out, do not register patients for the same programs in the cloud, or patient numbers can clash.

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
   Field:  http://192.168.5.10:5121
   Web:    http://192.168.5.10:5281
   ```

   The number can change on a different Wi-Fi. Always use the one the script prints.

### Connect the tablets

1. Join the tablet to the same Wi-Fi as the laptop.
2. Open Chrome and go to the **Field** address printed by the script.
3. Sign in with organization code `ecews` and your usual username and password.

### Stop the server

Close the API, Web and Field windows.

## After each outreach trip (needs internet)

1. Keep the LAN server running (`.\start-lan.ps1`), or start it again on the same laptop.
2. On the laptop Web UI, open **Administration → Upload to cloud** (`http://localhost:5281/admin/upload-cloud`).
3. Sign in to the form with your **cloud** ECEWS account (organization `ecews`, same password as online).
4. Click **Upload to cloud**. Repeat until the waiting count is 0.
5. Patient numbers from the trip stay the same in the cloud (for example `URUK-0007`).

Notes:
- Only records captured through **MedReach Field** while this laptop was the server are uploaded.
- Patients typed only into the laptop Web UI are not uploaded yet.
- Do not register patients for the same program in the cloud while the laptop is out.

## Troubleshooting

| Problem | Check |
| --- | --- |
| Tablet cannot open the page | Same Wi-Fi? Wi-Fi set to Private (Step 1)? Firewall step done (Step 2)? Using the address the script printed today? |
| "SQL Server Express is not running" | Run `Start-Service 'MSSQL$SQLEXPRESS'` in an Administrator PowerShell. |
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
