# Shared SQL Server on an Azure Windows VM

Run SQL Server Developer on Windows Server for the course project. Everyone runs their local ASP.NET API against the same `HarvestBridge` database. Each teammate uses a separate SSH key and SQL login. SQL Server listens only on the VM's loopback address. [Azure SQL Server VM setup](https://learn.microsoft.com/en-us/azure/azure-sql/virtual-machines/windows/create-sql-vm-portal)

## Set up the VM

1. In Azure Portal, check the remaining Azure for Students credit, the selected region's VM quota and the estimated cost. Choose a Windows Server 2022 VM with **Free SQL Server License: SQL Server 2022 Developer**, or the equivalent SQL Server Developer image. Select **Local** SQL connectivity, assign a static public IP for the tunnel and disable public inbound ports during creation. Developer Edition is for development and testing. Azure still charges for the VM and its resources. [Azure for Students offer](https://azure.microsoft.com/en-us/pricing/offers/ms-azr-0170p/) · [SQL connectivity modes](https://learn.microsoft.com/en-us/azure/azure-sql/virtual-machines/windows/ways-to-connect-to-sql)
2. Use Azure Run Command or Azure Bastion for administration. If you need to use RDP directly, allow TCP 3389 from the administrator's current public IP only and remove the rule when finished. Keep TCP 1433 and UDP 1434 closed in the Azure network security group and Windows Firewall. [Windows VM access](https://learn.microsoft.com/en-us/azure/virtual-machines/windows/connect-rdp)
3. In SQL Server Configuration Manager, enable TCP/IP for the default instance and set **Listen All** to **No**. In the IP Addresses tab, enable just `127.0.0.1`, leave **TCP Dynamic Ports** empty and set **TCP Port** to **1433** for that address. In SSMS on the VM, use Windows Authentication to enable **SQL Server and Windows Authentication mode** in the server properties. Restart the SQL Server service. Use Windows Authentication for VM administration and named SQL logins for the team. [SQL Server TCP port settings](https://learn.microsoft.com/en-us/sql/database-engine/configure-windows/configure-a-server-to-listen-on-a-specific-tcp-port) · [SQL authentication mode](https://learn.microsoft.com/en-us/sql/database-engine/configure-windows/change-server-authentication-mode)

### Verify SQL Server's identity

Install a server certificate that meets SQL Server's requirements. For a course VM without a CA, use Microsoft's self-signed certificate instructions on the VM. In SQL Server Configuration Manager select that certificate for the instance and restart it. Verify it loaded in the SQL Server error log. [SQL Server certificate setup](https://learn.microsoft.com/en-us/sql/database-engine/configure-windows/configure-sql-server-encryption)

Distribute the public server certificate (`.cer`) to teammates through a trusted channel and confirm its SHA-256 hash independently. For example, on the VM use `Get-FileHash -Algorithm SHA256 -Path .\harvestbridge-sql.cer` and on a Mac use `shasum -a 256 harvestbridge-sql.cer`. Keep the private key on the VM. The app pins this exact certificate using `ServerCertificate` and requires TLS with `Encrypt=Strict`. Distribute the new public certificate and update the pin when you renew it. If the team already has a CA, the app can instead validate the issuing chain and the DNS name in the certificate with `HostNameInCertificate`. [SqlClient encryption and certificate validation](https://learn.microsoft.com/en-us/sql/connect/ado-net/encryption-and-certificate-validation)

Before sharing access, connect once with the expected certificate file and confirm that connecting with a different certificate file fails. Prefer a current SSMS version for administrative SQL clients. For a pinned connection, select Strict encryption and set `Server Certificate=<absolute path to .cer>` in Additional Connection Parameters.

### Set up the SSH tunnel

Install OpenSSH Server on the VM. Create a non-administrator Windows account per teammate and add each to the local group `harvestbridge_ssh`. Each teammate generates a passphrase-protected Ed25519 key and gives the VM administrator the `.pub` file. Configure each key in `C:\ProgramData\ssh\harvestbridge_keys\<windows-username>` with the username as the filename. Restrict each key file to SYSTEM and Administrators for write access and its account for read access. [Install Windows OpenSSH](https://learn.microsoft.com/en-us/windows-server/administration/openssh/openssh_install_firstuse) · [Windows key-based authentication](https://learn.microsoft.com/en-us/windows-server/administration/openssh/openssh_keymanagement)

In `C:\ProgramData\ssh\sshd_config`, set these global directives before any `Match` block. Replace any earlier occurrence of the same directive. They limit SSH to public-key authentication and forwarding TCP to the local SQL Server.

```text
PasswordAuthentication no
PubkeyAuthentication yes
AllowGroups harvestbridge_ssh
AuthorizedKeysFile __PROGRAMDATA__/ssh/harvestbridge_keys/%u
AllowTcpForwarding local
PermitOpen 127.0.0.1:1433
AllowAgentForwarding no
MaxSessions 0
```

Validate it with `sshd.exe -t`, set `sshd` to automatic startup and restart the service. In Windows Firewall, scope the OpenSSH inbound rule to current team source IPs. In Azure's network security group, allow TCP 22 only from those same public IPs using exact CIDRs such as `192.0.2.15/32`. Test a tunnel and verify an interactive SSH shell is refused. When an IP changes, update its entry in both places. [Windows sshd configuration](https://learn.microsoft.com/en-us/windows-server/administration/OpenSSH/openssh-server-configuration) · [OpenSSH forwarding options](https://man.openbsd.org/sshd_config.5)

Get the SSH host fingerprint from the VM's administrative session, for example with `ssh-keygen -l -f C:\ProgramData\ssh\ssh_host_ed25519_key.pub`. Share that fingerprint separately from the public address. Each teammate compares it to the fingerprint shown by SSH before accepting the host on their first connection.

## Prepare the database

1. Run [bootstrap-harvestbridge.sql](sql/bootstrap-harvestbridge.sql) as the VM's SQL administrator. It creates the database, module schemas and application roles. It can be run repeatedly.
2. Create named SQL logins in SSMS under **Security → Logins**. Use a unique password per login and keep password policy enabled. Under **User Mapping**, map each login to `HarvestBridge`, set its default schema to `dbo` and select its assigned database role. Use the migration login only for updating the shared schema. Use the provisioning login only for creating verified participants. Create one runtime login for each developer running the API and a separate runtime login for a hosted API. [SQL Server login and user mapping](https://learn.microsoft.com/en-us/sql/relational-databases/security/authentication-access/create-a-login)
3. Mahir applies the reviewed migration from the agreed integration commit using the migration login. Run the bootstrap script again after applying the initial migrations so it can grant permissions on the new Identity tables and read access to the migration history for the readiness check.

| Database role | Permissions |
| --- | --- |
| `HarvestBridgeMigration` | Schema and data changes for EF migrations in the application database. |
| `HarvestBridgeRuntime` | Reads Identity, writes account-registration and login data, and reads and writes the business schemas. |
| `HarvestBridgeProvisioner` | Creates verified participant accounts. Add narrowly scoped provider membership grants when the Logistics adapter is integrated. |

The role grants in this database are separate from participant roles in the application. The team's runtime logins have direct access to development data, so keep this database limited to synthetic records. Standard application users sign in through the portal.

### Apply migrations

Use the connection string format below with the migration login. The EF commands target the DAL migration project and start through the API project, which provides configuration. Inject the connection as `ConnectionStrings__HarvestBridge` into the shell that runs the migration, then clear the variable. On Windows you can also generate the idempotent script from the repository root and execute it in SSMS using the migration login with `HarvestBridge` selected.

```sh
dotnet tool restore
dotnet ef migrations script --project DataAccess --startup-project Presentation/Api/HarvestBridge.csproj --idempotent --output harvestbridge-migrations.sql
```

On macOS, this runs the direct update in Bash or Zsh without changing the saved runtime connection.

```sh
printf 'Migration SQL connection string: '
IFS= read -rs harvest_bridge_migration_connection
printf '\n'
ConnectionStrings__HarvestBridge="$harvest_bridge_migration_connection" dotnet ef database update --project DataAccess --startup-project Presentation/Api/HarvestBridge.csproj
unset harvest_bridge_migration_connection
```

Announce the schema update to the team and have one migration operator run it. Check `dbo.__EFMigrationsHistory` after applying the script. Keep generated staging files outside commits. Run concurrent workflow tests in a separate disposable database using a test login with schema creation permissions. [EF Core migration deployment](https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations/applying) · [SQL Server test setup](postman/README.md)

## Connect from each teammate's computer

1. Create your `.ssh` directory if it does not exist. Generate a key with `ssh-keygen -t ed25519 -f ~/.ssh/harvestbridge` if you haven't already done so. Send the public key to the VM administrator. Once your account and source IP are enabled, keep this tunnel running in its own terminal. Substitute your Windows account and the VM's public IP or name.

   ```sh
   ssh -i ~/.ssh/harvestbridge -o IdentitiesOnly=yes -o HostKeyAlgorithms=ssh-ed25519 -o ExitOnForwardFailure=yes -o ServerAliveInterval=30 -N -L 127.0.0.1:11433:127.0.0.1:1433 windows-username@vm-address
   ```

2. Set the API's local `ConnectionStrings:HarvestBridge` User Secret to this connection string. Use your own SQL login, password and local certificate path. The Windows login used in SSH is separate from the SQL login. Put quotes around a connection string value containing a semicolon. Follow [SqlClient connection string syntax](https://learn.microsoft.com/en-us/sql/connect/ado-net/connection-string-syntax) for other special characters.

   ```text
   Server=tcp:127.0.0.1,11433;Database=HarvestBridge;User ID=<your-sql-login>;Password=<your-password>;Encrypt=Strict;TrustServerCertificate=False;ServerCertificate=<absolute-path-to-certificate>;Connect Timeout=15
   ```

   On macOS or Linux with Python 3, this writes the secret from a hidden prompt without saving the connection string in shell history.

   ```sh
   python3 -c 'import getpass, json; print(json.dumps({"ConnectionStrings:HarvestBridge": getpass.getpass("SQL connection string: ")}))' |
     dotnet user-secrets set --project Presentation/Api/HarvestBridge.csproj
   ```

   On Windows, use the IDE's **Manage User Secrets** action or the equivalent prompt in PowerShell 7.

   ```powershell
   $harvestBridgeSqlConnection = Read-Host 'SQL connection string' -MaskInput
   @{ 'ConnectionStrings:HarvestBridge' = $harvestBridgeSqlConnection } |
       ConvertTo-Json -Compress |
       dotnet user-secrets set --project Presentation/Api/HarvestBridge.csproj
   Remove-Variable harvestBridgeSqlConnection
   ```

3. From the project root, run `dotnet dev-certs https --trust` once and start the API with `dotnet run --project Presentation/Api/HarvestBridge.csproj --launch-profile https`. Open `https://localhost:7062/api/v1/health/ready` and check for HTTP 200. Register a synthetic Buyer or Farmer through the app. A teammate can sign in to the same test account through their local API to confirm both APIs use the shared database. The Postman collection contains the account requests and cookie/CSRF setup. [Postman setup](postman/README.md)

To provision a coordinator, temporarily use the provisioning connection for the command below. It prompts for the participant's password. Provider staff provisioning uses the same command with the intended role and `--provider-id` after Logistics supplies the provider adapter.

```sh
dotnet run --project Presentation/Api/HarvestBridge.csproj --launch-profile https -- provision-participant \
  --role Coordinator --email 'coordinator@example.test' --display-name 'Cooperative Coordinator'
```

Keep SQL passwords out of Git, team chat, and Postman. Share credentials individually using your team's secure password-sharing method. If a teammate stops using the database, disable their SQL login, terminate any active sessions for it, and remove their SSH key and source IP rule.

## Operate the shared VM

Agree on when the database will be running. Use **Stop** in Azure Portal or `az vm deallocate` outside team work and confirm the state is **Stopped (deallocated)**. Azure can still bill for disks and other attached resources. Before changes to the shared schema, keep a SQL Server backup on persistent storage and verify it can be restored to a separate database. [Azure VM power states](https://learn.microsoft.com/en-us/azure/virtual-machines/states-billing) · [SQL Server backups](https://learn.microsoft.com/en-us/sql/relational-databases/backup-restore/back-up-and-restore-of-sql-server-databases)

For the team's overnight schedule, 8:00 pm–6:00 am Dhaka time corresponds to 14:00–00:00 UTC. The course VM uses an Azure Logic Apps recurrence at 14:00 UTC and Azure VM auto-shutdown at 00:00 UTC. The workflow's managed identity starts this specific VM and disables its own workflow after the last scheduled start on December 31, 2026. The VM's final scheduled shutdown is January 1, 2027 at 6:00 am Dhaka time. Check the Logic App's run history for startups and the VM's Activity log for deallocations. [Auto-shutdown](https://learn.microsoft.com/en-us/azure/virtual-machines/auto-shutdown-vm) · [Logic Apps recurrence trigger](https://learn.microsoft.com/en-us/azure/connectors/connectors-native-recurrence)
