# MailStorage

MailStorage archiviert E-Mails aus POP3-Postfächern und Thunderbird-Mbox-Dateien in einer lokalen SQLite-Datenbank. Die Weboberfläche wird von Kestrel unter `/api` und als statische Webanwendung bereitgestellt.

## Installation

### Voraussetzungen

- Windows x64
- [ASP.NET Core Runtime 10](https://dotnet.microsoft.com/download/dotnet/10.0) (frameworkabhängige Veröffentlichung, `SelfContained=false`)
- Ein lokaler Windows-Benutzer für den Dienst (kein Cloud-/Entra-Konto, da Windows Dienste nicht mit solchen Konten anmelden kann)

### Dateien bereitstellen

Das Release-ZIP aus den GitHub Releases (oder ein eigener `dotnet publish`-Build) nach `D:\workdir\Programme\MailStorage` entpacken. Der Ordner enthält unter anderem:

```text
D:\workdir\Programme\MailStorage\
  MailStorage.exe
  MailStorage.dll
  appsettings.json
  wwwroot\
  Licenses\
  THIRD-PARTY-NOTICES.md
```

`appsettings.json` anpassen:

```json
{
  "Urls": "http://127.0.0.1:11411",
  "StoragePath": "D:\\workdir"
}
```

- `Urls`: Adresse und Port von Kestrel (Standard: `http://127.0.0.1:11411`).
- `StoragePath`: Verzeichnis für `mailstorage.sqlite`. Ein absoluter Pfad gilt direkt, ein relativer Pfad bezieht sich auf den Anwendungsordner. Der Dienstbenutzer benötigt dort Lese- und Schreibrechte.
- Kontodaten (POP3/SMTP) werden nicht in `appsettings.json` gepflegt, sondern in der SQLite-Datenbank gespeichert und in der Oberfläche unter **Einstellungen → Konten** verwaltet.

### Dienstbenutzer anlegen

In einer Administrator-PowerShell:

```powershell
net user MailStorageSvc "<Passwort>" /add /passwordchg:no
```

Dem Konto Schreibrechte auf das Datenverzeichnis und Leserechte auf den Programmordner geben:

```powershell
icacls "D:\workdir" /grant "MailStorageSvc:(OI)(CI)M"
icacls "D:\workdir\Programme\MailStorage" /grant "MailStorageSvc:(OI)(CI)RX"
```

Damit der Dienst das Konto verwenden darf, in `services.msc` beim Dienst **MailStorage** unter **Anmelden** das Konto `.\MailStorageSvc` mit Passwort eintragen. Alternativ kann das Recht **„Als Dienst anmelden“** über `secpol.msc` unter **Lokale Richtlinien → Zuweisen von Benutzerrechten** gesetzt werden.

> `sc.exe config ... password=...` schreibt das Passwort in die Kommandozeile und kann in Logs auftauchen. Daher die Kontoeinstellung besser über `services.msc` vornehmen.

### Windows-Dienst anlegen

In einer Administrator-PowerShell:

```powershell
New-Service `
  -Name "MailStorage" `
  -BinaryPathName '"D:\workdir\Programme\MailStorage\MailStorage.exe"' `
  -DisplayName "MailStorage" `
  -Description "MailStorage Archiv- und POP3-Dienst" `
  -StartupType Automatic
```

Anschließend in `services.msc` beim Dienst **MailStorage** unter **Anmelden** das Konto `.\MailStorageSvc` eintragen.

Alternativ klassisch:

```powershell
sc.exe create MailStorage binPath= '"D:\workdir\Programme\MailStorage\MailStorage.exe"' start= auto DisplayName= "MailStorage"
sc.exe description MailStorage "MailStorage Archiv- und POP3-Dienst"
```

### POP3-/SMTP-Passwort hinterlegen

Das Passwort wird im Windows Credential Manager des Dienstbenutzers gespeichert. Es muss deshalb **unter genau dem Konto** hinterlegt werden, unter dem der Dienst läuft (`.\MailStorageSvc`). Dafür mit `runas` eine Konsole als Dienstbenutzer öffnen:

```powershell
runas /user:.\MailStorageSvc "cmd /k"
```

Nach Eingabe des Windows-Passworts öffnet sich eine neue Konsole. Darin:

```bat
cd /d D:\workdir\Programme\MailStorage
MailStorage.exe --set-pop3-password
```

Im anschließenden Abfragefenster das Mail-Passwort eingeben. Optional die POP3-Verbindung testen:

```bat
MailStorage.exe --test-pop3
```

Der Dienst muss unter demselben Benutzerkonto laufen, damit er auf den Credential-Manager-Eintrag zugreifen kann.

### Dienst starten und prüfen

```powershell
Start-Service MailStorage
Get-Service MailStorage
Invoke-WebRequest 'http://127.0.0.1:11411/' -UseBasicParsing
```

Status und Konfiguration des Dienstes prüfen:

```powershell
sc.exe query MailStorage
sc.exe qc MailStorage
```

Meldet `sc start MailStorage` den Fehler **1068**, prüft `sc.exe qc MailStorage` das Dienstkonto. Der Dienst muss unter einem lokalen Windows-Benutzer oder unter `LocalSystem` laufen; Cloud-/Entra-Konten sind als Dienstkonto nicht verwendbar. Bei `LocalSystem` ist jedoch das im Benutzer-Credential-Manager gespeicherte Mail-Passwort nicht sichtbar, deshalb ist ein lokales Dienstkonto mit dort hinterlegtem Passwort der empfohlene Weg.

### Installation aktualisieren

```powershell
Stop-Service MailStorage
# neue Release-Dateien nach D:\workdir\Programme\MailStorage kopieren
# appsettings.json und Datenbank dabei erhalten
Start-Service MailStorage
```

Die Datenbank liegt im unter `StoragePath` konfigurierten Verzeichnis und bleibt beim Austausch des Programmordners erhalten.

### Protokolle und Fehleranalyse

- Logdatei: `<StoragePath>\mailstorage.log` (im Beispiel: `D:\workdir\mailstorage.log`)
- Rotation: maximal 5 MB pro Datei, bis zu 5 rotierte Dateien `mailstorage.1.log` bis `mailstorage.5.log`
- Live mitlesen: `Get-Content "D:\workdir\mailstorage.log" -Wait -Tail 50`
- Dienststatus: `sc.exe query MailStorage`
- Dienstkonfiguration: `sc.exe qc MailStorage`
- Portprüfung: `Get-NetTCPConnection -LocalPort 11411 -State Listen`
