# Deploy MedReach to IIS from GitHub

## Recommended: push → build → auto-deploy

After a **one-time** self-hosted runner install on the IIS machine, every push to `main` that changes `Renaissance.AspNet` will:

1. Build API + Web + Field on GitHub (`publish` job)
2. Publish release tag **`iis-latest`**
3. Deploy that package on the IIS server (`deploy` job, label `medreach-iis`)

### One-time runner setup (on the IIS server)

1. Install **.NET 10 ASP.NET Core Hosting Bundle** if missing, then `iisreset`
2. Open **elevated PowerShell**
3. Get a registration token (expires in ~1 hour):

```powershell
# From any machine with GitHub CLI signed in:
gh api -X POST repos/gwinsedevscloud-rgb/Renaissance.ASP.NET/actions/runners/registration-token --jq .token
```

Or create one in the browser:  
https://github.com/gwinsedevscloud-rgb/Renaissance.ASP.NET/settings/actions/runners/new

4. On the IIS server:

```powershell
Set-ExecutionPolicy Bypass -Scope Process -Force
Invoke-WebRequest -UseBasicParsing `
  -Uri "https://raw.githubusercontent.com/gwinsedevscloud-rgb/Renaissance.ASP.NET/main/Renaissance.AspNet/deploy/Register-MedReachRunner.ps1" `
  -OutFile "$env:TEMP\Register-MedReachRunner.ps1"
& "$env:TEMP\Register-MedReachRunner.ps1"
```

Paste the token when asked. The script installs the runner as a Windows service under **SYSTEM** with label **`medreach-iis`**.

5. Confirm the runner shows **Idle**:  
   https://github.com/gwinsedevscloud-rgb/Renaissance.ASP.NET/settings/actions/runners

Optional: if the site is not under `C:\inetpub\wwwroot\MedReach`, set a machine environment variable `MEDREACH_SITE_PATH` to the real folder (for example `C:\inetpub\MedReach`) and restart the runner service.

## Manual install (fallback)

If the runner is offline, download and run the installer yourself:

```powershell
Set-ExecutionPolicy Bypass -Scope Process -Force
Invoke-WebRequest -UseBasicParsing `
  -Uri "https://raw.githubusercontent.com/gwinsedevscloud-rgb/Renaissance.ASP.NET/main/Renaissance.AspNet/deploy/Install-MedReachFromGitHub.ps1" `
  -OutFile "$env:TEMP\Install-MedReachFromGitHub.ps1"
& "$env:TEMP\Install-MedReachFromGitHub.ps1"
iisreset
```

The script:

- Downloads `iis-latest` from GitHub (or uses `-ZipPath` / `-PackageDir` from Actions)
- Deploys to `C:\inetpub\wwwroot\MedReach` (or an existing `C:\inetpub\MedReach`)
- Creates IIS site `MedReach` (host `medreach.ecews.org`) + `/api` and `/field`
- Keeps DB/JWT secrets in `<SitePath>\config\api-secrets.json`
- Does **not** touch SQL

## Manual HTTPS

In IIS Manager, add an HTTPS binding for `medreach.ecews.org` with your certificate.

## What GitHub Actions produces

- Actions artifact `MedReach-IIS`
- GitHub Release tag **`iis-latest`** (`MedReach-IIS.zip`)
