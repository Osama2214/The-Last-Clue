# Azure deployment

Run once the team has an Azure account. Replace `<app>` and `<sql>` with unique names.

```powershell
az login
$rg="rg-lastclue"; $loc="westeurope"; $app="<app>"; $sql="<sql>"; $db="lastclue"; $user="lastclueadmin"
$pw = Read-Host "SQL admin password"

az group create -n $rg -l $loc
az appservice plan create -g $rg -n plan-lastclue --is-linux --sku B1
az webapp create -g $rg -p plan-lastclue -n $app --runtime "DOTNETCORE:10.0"
az webapp update -g $rg -n $app --https-only true
az webapp config set -g $rg -n $app --web-sockets-enabled true --always-on true --min-tls-version 1.2

az sql server create -g $rg -n $sql -l $loc -u $user -p $pw --minimal-tls-version 1.2
az sql db create -g $rg -s $sql -n $db -e GeneralPurpose --compute-model Serverless -f Gen5 -c 1 --use-free-limit --free-limit-exhaustion-behavior AutoPause
az sql server firewall-rule create -g $rg -s $sql -n AllowAzure --start-ip-address 0.0.0.0 --end-ip-address 0.0.0.0

az webapp config connection-string set -g $rg -n $app -t SQLAzure --settings Default="Server=tcp:$sql.database.windows.net,1433;Database=$db;User ID=$user;Password=$pw;Encrypt=True"
az webapp config appsettings set -g $rg -n $app --settings ASPNETCORE_FORWARDEDHEADERS_ENABLED=true AppOptions__AllowedOrigin="https://$app.azurewebsites.net" AiProvider__Enabled=false DataProtection__KeysPath=/home/data-protection-keys
```

Then:

1. Apply `db/release-001.sql` and `db/release-002.sql` to the database ([ops.md](ops.md)).
2. Get the publish profile: `az webapp deployment list-publishing-profiles -g $rg -n $app --xml`. In GitHub → Settings → Secrets and variables → Actions, add secret `AZURE_WEBAPP_PUBLISH_PROFILE` (that XML) and variable `AZURE_WEBAPP_NAME` (`<app>`). Every push to `main` then deploys and checks `/health`.
3. Seed the admin and settings, then run `tools/bootstrap-library.py --base-url https://<app>.azurewebsites.net`.

B1 costs about USD 13 a month; the SQL free offer is free. Delete everything with `az group delete -n rg-lastclue`.
