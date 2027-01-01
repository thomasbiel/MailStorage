# MailStorage mit .NET 10 und Kestrel

## Architektur und Betrieb

MailStorage baut auf dem vorhandenen ASP.NET-Core-Projekt für .NET 10 auf. Kestrel liefert die statischen HTML-, CSS- und JavaScript-Dateien der Weboberfläche und stellt die ASP.NET Core Minimal APIs unter `/api` bereit. Im selben Prozess ruft `EmailFetcher` die Mails mit MailKit per POP3 ab. Der Worker ruft jedes POP3-Konto nach dem in SQLite gespeicherten Intervall ab. Die Vorgabe sind 15 Minuten. API, Worker und manueller Mbox-Import nutzen dieselbe Archivspeicherung in SQLite. [ASP.NET Core Hosted Services](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/host/hosted-services?view=aspnetcore-10.0)

Die Anwendung wird frameworkabhängig in einem Veröffentlichungsordner bereitgestellt (`SelfContained=false`). Der Ordner enthält die startbare EXE und ihre Abhängigkeiten, einschließlich der nativen SQLite-Bibliotheken. SQL-Migrationen, statische Webdateien und Lizenzhinweise werden mitgeliefert. Auf dem Zielsystem muss die ASP.NET-Core-10-Laufzeit installiert sein. [Veröffentlichungsarten in .NET](https://learn.microsoft.com/en-us/dotnet/core/deploying/)

Erstes Betriebsziel ist Windows. `MailStorage.exe` lässt sich direkt starten oder mit der vorhandenen Windows-Dienstintegration automatisch beim Hochfahren ausführen. Die SQLite-Datenbank liegt im Verzeichnis `StoragePath` auf oberster Ebene in `appsettings.json`. Ein absoluter Pfad gilt direkt, ein relativer Pfad bezieht sich auf den Anwendungsordner. Geschützte Konfiguration und Logs bleiben außerhalb der ausführbaren Datei. Kestrel bindet standardmäßig an `127.0.0.1`. Für den Zugriff aus dem Heimnetz wird ein HTTPS-Endpunkt mit Zertifikat in Kestrel konfiguriert. Für die erste Version ist ein Web-Login mit Zugriff auf alle eingerichteten Konten vorgesehen.

### POP3-Zugang

Server, Port, Transportverschlüsselung, Benutzername und Abrufintervall in Minuten werden in der SQLite-Tabelle `accounts` gespeichert und in der Oberfläche unter „Einstellungen → Konten“ verwaltet. Die Datenbank ist dafür maßgeblich; es gibt keine Übernahme aus `appsettings`. Das Passwort wird per `--set-pop3-password` direkt im jeweiligen Betriebssystem-Tresor gespeichert. Windows verwendet die Anmeldeinformationsverwaltung, macOS die Keychain und Linux den Secret Service über `secret-tool` mit GNOME Keyring oder KWallet als Anbieter. Da der Tresor an den Betriebssystembenutzer gebunden ist, verwendet der laufende MailStorage-Prozess das Benutzerkonto, unter dem das Passwort hinterlegt wurde.

`--test-pop3` meldet sich an und liest bei einem gefüllten Postfach eine Nachricht probeweise. Der Test gibt nur Status und Anzahl aus. Beide Abrufpfade belassen die Nachrichten auf dem POP3-Server. WEB.DE verwendet `pop3.web.de:995` mit TLS und erfordert die Freigabe des POP3-Zugriffs im Postfach. [WEB.DE-Serverdaten](https://hilfe.web.de/pop-imap/pop3/serverdaten.html) · [POP3 aktivieren](https://hilfe.web.de/email/einstellungen/pop3-imap-einschalten.html)

Der Postausgang verwendet `EmailSender` mit den SMTP-Einstellungen des in der Datenbank hinterlegten POP3-Kontos. Absender und Passwort stammen vom eingerichteten Mailkonto. `EmailFetcher:Enabled=false` pausiert den POP3-Abruf und die serverseitige Bereinigung. Die Kontokonfiguration bleibt für den Versand verfügbar.

Der reguläre Abruf belässt die Mails auf dem Server. Ein separater Hintergrunddienst prüft stündlich, welche Nachrichten die unter „Einstellungen → Konten“ festgelegte Aufbewahrung überschreiten. Die Vorgabe sind drei Kalendermonate. Ein leeres Feld schaltet das Löschen für dieses Konto ab. Für das Alter gilt der erste verwendbare `Received`-Zeitpunkt, ersatzweise das Versanddatum. Vor dem Löschen importiert der Dienst ältere Nachrichten, die noch nie verarbeitet wurden. Die Löschungen werden beim regulären Beenden der POP3-Sitzung wirksam. [MailKit-Dokumentation zu POP3](https://mimekit.net/docs/html/Retrieving-Messages-With-POP3.htm)

## Weboberfläche und HTTP-API

Die Oberfläche verwendet Lit 3 für Web Components in TypeScript. Die Archivansicht hält den Zustand für Ordner, Suche, Sortierung und ausgewählte Nachricht. TypeScript beschreibt die API-Payloads, Nachrichtenmodelle und Einstellungen. Vite dient als Entwicklungsserver und baut die HTML-, CSS- und JavaScript-Dateien für den .NET-Veröffentlichungsordner. Auf dem Zielsystem liefert Kestrel die fertigen Dateien aus. Die Oberfläche ruft die API per `fetch()` unter derselben Adresse auf. [Lit mit TypeScript und Vite](https://lit.dev/docs/v3/tools/development/) · [Vite-Bereitstellung](https://vite.dev/guide/static-deploy.html)

In der CI läuft `tsc --noEmit` als eigener Schritt. Vite übersetzt TypeScript zu JavaScript, die Typprüfung übernimmt der TypeScript-Compiler. [TypeScript in Vite](https://vite.dev/guide/features.html#typescript)

### Archivansicht

- **Die Inbox ist die Startansicht.** Jede Mail liegt in genau einem Ordner. Neue POP3-Mails landen in der Inbox, falls keine aktive Regel einen Zielordner bestimmt. Ein Klick in der Seitenleiste öffnet den gewählten Ordner.
- **Rechts steht die Nachrichtenliste zum gewählten Ordner.** Die Seitengröße passt sich der Fensterhöhe an, sodass alle Zeilen vollständig sichtbar sind. Die Spalten **Eingangsdatum**, **Betreff**, **Absender**, **Anhänge** und **Größe** sind sortierbar. Eine Büroklammer in der Anhangsspalte kennzeichnet Mails mit Anhängen. Die Größe entspricht der Bytezahl der Originalmail. Standardmäßig erscheinen die neuesten Eingänge oben. Der Betreff ungelesener Mails ist fett. Die Liste verwendet dieselbe Hintergrundfarbe wie die linke Leiste.
- Die Suchleiste steht oberhalb von Ordnerliste und Nachrichtenliste. Die Textsuche lässt sich mit dem aktuell gewählten Ordner kombinieren.
- Die erste Spalte bietet Auswahlkästchen. Ein Klick in ihren Spaltenkopf wählt alle sichtbaren Mails aus oder hebt die Auswahl auf. Wer eine markierte Mail auf einen Ordner zieht, verschiebt alle ausgewählten Mails gemeinsam. Auch das Ändern des Lesestatus über das Kontextmenü einer markierten Mail gilt für die gesamte Auswahl. Die Detailansicht zeigt den aktuellen Ordner und bietet „In Ordner verschieben“ an.
- Am unteren Rand der Seitenleiste steht unter einer Trennlinie die Überschrift „Einstellungen“ mit den Menüpunkten „Ordner“, „Regeln“ und „Konten“.
- Unter „Einstellungen → Ordner“ lassen sich Ordner anlegen und verwalten. Beim Auflösen wechseln die Mails in den gewählten Zielordner. Beim Entfernen wechseln sie in die Inbox. In beiden Fällen bleiben die Importquellen erhalten.
- Unter „Einstellungen → Konten“ lassen sich POP3-Konten anlegen, bearbeiten und löschen. Der Mbox-Import legt sein Archivkonto automatisch an. Für POP3-Konten werden Server, Port, Verschlüsselung, Benutzername und Abrufintervall sowie optional die SMTP-Einstellungen für den Postausgang gepflegt. Die Kontodaten liegen in SQLite. Passwörter liegen im Betriebssystem-Tresor. Der Button „Testen“ prüft POP3 und SMTP nacheinander und zeigt das Ergebnis als Inline-Icon mit Status und Tooltip in der Kontobeschreibung an.
- In der Ordnerverwaltung lässt sich für jeden Ordner eine optionale Altersgrenze in Tagen festlegen oder entfernen. Der Papierkorb hat standardmäßig eine Altersgrenze von 90 Tagen (drei Monaten). Ein neuer BackgroundWorker löscht regelmäßig Mails, deren Eingangsdatum (ersatzweise Maildatum) älter als die Grenze ihres Ordners ist. Mails ohne Datum bleiben erhalten. Gelöschte POP3-UIDLs werden als Tombstones aufbewahrt, damit der Abruf sie nicht erneut archiviert.
- Die Reihenfolge links lässt sich am Ziehgriff ändern und wird in SQLite gespeichert. Inbox und Papierkorb sind Systemordner. Der Papierkorb hat eine feste Position. Neben dem Namen steht die Mailanzahl im Format „ungelesen / gesamt“.
- Ein Klick auf eine Mail öffnet ihre Detailansicht im rechten Bereich und markiert die Mail nach dem Laden als gelesen. Die Detailansicht bietet Antworten und Weiterleiten. Weblinks und Mailadressen mit `mailto:` sind im Klartext anklickbar. „Löschen“ verschiebt die Mail in den Papierkorb. Beim Zurückgehen bleiben Ordner, Suche und Sortierung erhalten. Bei schmalem Fenster lässt sich die Ordnerliste einblenden.
- Das Kontextmenü einer Mailzeile bietet Gelesen- oder Ungelesen-Markierung, Antworten, Weiterleiten und „Regel erzeugen“. Antworten und Weiterleitungen werden in MailStorage bearbeitet und per SMTP gesendet. Beim Weiterleiten werden die Anhänge der Originalmail mitgesendet.
- Rechts neben dem Suchfeld steht „Neue E-Mail schreiben“ für eine neue Nachricht. Der Editor enthält An, Betreff und Nachricht sowie einen Bereich für Anhänge, in den Dateien per Drag & Drop oder Dateiauswahl hinzugefügt und vor dem Senden wieder entfernt werden können. Cc- und Bcc-Felder werden bei Bedarf über „Cc hinzufügen“ und „Bcc hinzufügen“ eingeblendet und können wieder entfernt werden. Eine visuelle Emoji-Auswahl mit Kategorien, Suche über deutsche und englische Begriffe sowie Tooltip-Begriffen je Emoji fügt Emojis an der Cursorposition in Betreff oder Nachricht ein. „Abbrechen“ fragt in einem Overlay-Dialog nach, bevor der Entwurf verworfen wird.
- Die Detailansicht zeigt Anhänge als kompakte Sticker mit Dateityp-Icon und Dateinamen aus dem Metadatenindex. Die Sticker brechen je nach Fensterbreite auf mehrere Zeilen um. Öffnen und Speichern stehen im Kontextmenü des jeweiligen Stickers. „Alle als ZIP speichern“ legt jeden Anhang als eigene Datei ins ZIP. Angehängte ZIP-Dateien bleiben darin unverändert.
- Die Sticker-Icons sind 16 × 16 Pixel groß. Unter Windows stammen sie aus der Dateizuordnung des Systems und werden anhand der Dateiendung zwischengespeichert. Andere Systeme oder fehlende Dateizuordnungen verwenden die eingebauten Symbole.

Der Papierkorb ist links als eigener Ordner erreichbar. Dort sind Mails lesbar, durchsuchbar und als `.eml` abrufbar. Erfolgreich versendete Mails werden im Systemordner `Gesendet` abgelegt. In der Listenansicht dieses Ordners zeigt die Absender-Spalte stattdessen den Empfänger an; in allen anderen Ordnern bleibt der Absender sichtbar.

Gleichnamige Importordner erscheinen einmal in der Liste. Die Ordner zählen jede Mail genau einmal.

Aktiver Ordner, Textsuche und Sortierung stehen in der URL. Beim Neuladen stellt die Oberfläche diese Auswahl wieder her. Fehlt bei einer Mail das ursprüngliche Eingangsdatum, verwendet die Liste ersatzweise das Maildatum. Nachrichten ohne beide Datumswerte stehen bei Datumssortierung am Ende.

### API

Änderungen an Tags, Kontakten, Adressbüchern, Verteilern und Regeln laufen ebenfalls über die API. Der Zugriff auf Konten und Archivdaten erfordert eine Anmeldung. Das gilt auch für den `.eml`-Download.

| Beispiel | Ergebnis |
| --- | --- |
| `GET /api/folders` | Inbox, weitere Ordner und Papierkorb mit Nachrichtenzahlen. |
| `POST /api/folders`, `PUT /api/folders/42`, `DELETE /api/folders/42` | Legt einen Ordner an, benennt ihn um oder verschiebt beim Entfernen seine Mails in die Inbox. |
| `PUT /api/folders/order` | Speichert die Reihenfolge der Ordner. |
| `PUT /api/folders/42/retention` | Setzt mit `retentionDays` eine Altersgrenze in Tagen oder entfernt sie mit `null`. |
| `POST /api/folders/42/dissolve` | Verschiebt die Mails nach `targetId` und entfernt den ursprünglichen Ordner. |
| `GET /api/messages?folderId=42&sort=receivedAt&direction=desc` | Nachrichten aus dem gewählten Ordner als JSON. Für Systemordner steht auch `systemFolder=inbox`, `systemFolder=sent` oder `systemFolder=trash` zur Verfügung. `search` durchsucht die Mails in diesem Ordner. |
| `GET /api/messages/42` | Nachrichtendetails mit Klartext, aktuellem Ordner und Anhangsmetadaten. |
| `GET /api/messages/42/rule-source` | Betreff, Absender- und Empfängeradressen sowie Klartext für den Regeleditor. |
| `GET /api/events` | Server-Sent-Events-Stream; meldet `messages-changed`, wenn neue Mails archiviert wurden, damit die Oberfläche Liste und Ordnerzähler aktualisiert. |
| `GET /api/accounts` | Konten mit POP3-/SMTP-Einstellungen und Status des letzten Abrufs als JSON. |
| `POST /api/accounts`, `PUT /api/accounts/7`, `DELETE /api/accounts/7` | Legt ein Konto an, ändert seine Daten oder löscht es. `pop3PollIntervalMinutes` legt das Abrufintervall fest. `pop3RetentionMonths` setzt die Aufbewahrung auf dem Server. `0` schaltet die Bereinigung ab. |
| `POST /api/accounts/7/test` | Prüft POP3 und SMTP nacheinander und liefert die Ergebnisse für beide Dienste zurück. |
| `GET /api/messages/42/eml` | Originalnachricht als `.eml`-Download. |
| `GET /api/messages/42/html` | Formatierte Ansicht der Nachricht (HTML-Inhalt aus der Originalmail, sonst Klartext) mit sandboxed Content-Security-Policy für die eingebettete Anzeige. |
| `GET /api/messages/42/attachments/1` | Öffnet einen Anhang im Browser, sofern der Dateityp unterstützt wird. `?download=true` speichert ihn als Datei. |
| `GET /api/messages/42/attachments.zip` | Lädt alle Anhänge der Nachricht in einem ZIP herunter. |
| `PUT /api/messages/42/folder` | Verschiebt die Mail in den im Feld `folderId` angegebenen Ordner. |
| `PUT /api/messages/folder` | Verschiebt die in `messageIds` ausgewählten Mails gemeinsam in den Ordner `folderId`. |
| `PUT /api/messages/42/read` | Speichert, dass die Nachricht in MailStorage gelesen wurde. |
| `DELETE /api/messages/42/read` | Markiert die Mail als ungelesen. |
| `PUT /api/messages/read` | Setzt den Lesestatus `isRead` für die ausgewählten `messageIds`. |
| `GET /api/compose/new` | Bereitet eine neue E-Mail mit leerem Cc/Bcc, Betreff und Text im Editor vor. |
| `POST /api/compose/new` | Sendet eine neue E-Mail mit `to`, `cc`, `bcc`, `subject`, `body` und optionalen `attachments` per SMTP. |
| `GET /api/messages/42/compose/reply`, `GET /api/messages/42/compose/forward` | Bereitet Antwort oder Weiterleitung im Editor vor. |
| `POST /api/messages/42/compose/reply`, `POST /api/messages/42/compose/forward` | Sendet den bearbeiteten Inhalt mit `cc`, `bcc` und optionalen zusätzlichen `attachments` per SMTP. |
| `PUT /api/messages/42/trash` | Verschiebt die Nachricht in den Papierkorb, dessen Liste über `GET /api/messages?systemFolder=trash` abrufbar ist. |
| `GET /api/rules` | Regeln mit Bedingungen, Aktionen, Kontobindung und Aktivierungszustand. |
| `POST /api/rules`, `PUT /api/rules/7`, `DELETE /api/rules/7` | Legt eine Regel an, ändert sie oder löscht sie. |
| `POST /api/rules/7/execute` | Wendet eine Regel auf vorhandene aktive Mails an und meldet die Anzahl der Änderungen. |

Die API sortiert die gesamte Trefferliste. `sort` akzeptiert `receivedAt`, `subject`, `sender`, `hasAttachments` und `sizeBytes`. `direction` akzeptiert `asc` und `desc`. Bei gleichem Sortierwert entscheidet die Nachrichten-ID über die Reihenfolge. Mails ohne Größenangabe stehen bei der Sortierung nach Größe jeweils am Ende. `limit` begrenzt die Seitengröße auf 1 bis 250 Mails und verwendet standardmäßig 25.

### Regeln

- Regeln stehen in der Oberfläche unter „Regeln verwalten“ und über die API zur Verfügung. Eine Regel hat einen Namen, mindestens eine Aktion, einen Aktivierungszustand und wahlweise eine Kontobindung. Ohne Kontobindung gilt sie für alle Konten.
- Der Button „Aktionen“ pro Regel öffnet ein Dropdown zum Aktivieren oder Deaktivieren, Ausführen, Bearbeiten und Löschen. „Ausführen“ berücksichtigt die gespeicherte Kontobindung und wendet auch deaktivierte Regeln einmalig an.
- „Regel erzeugen“ öffnet den Editor mit Vorschlägen aus der gewählten Mail. Eine Adresse oder der Betreff lässt sich direkt in eine Bedingung übernehmen. Für eine Mailtextbedingung kann der Benutzer eine Textstelle markieren und übernehmen. Der Entwurf wird über „Regel speichern“ gespeichert.
- Eine Regel enthält mindestens eine Bedingung. Bedingungstypen sind Absender, Empfänger, Betreff und Mailtext. Textvergleiche ignorieren Groß- und Kleinschreibung. Für Absender und Empfänger gilt der Operator `addressOrDomain`: er trifft die vollständige Adresse oder eine Domainangabe nach dem `@` (auch mit führendem `@`). Für Betreff und Mailtext stehen `contains` und `startsWith` zur Verfügung. Innerhalb einer Regel müssen alle Bedingungen erfüllt sein.
- Eine Regel kann Mails verschieben und als gelesen markieren. Beim POP3-Abruf hat ein passender Papierkorb als Ziel Vorrang. Treffen mehrere Regeln mit anderen Zielordnern zu, entscheidet die älteste Regel mit Zielordner. Jede passende Regel kann das Gelesen-Markieren auslösen. Bei Mbox-Importen wirken Regeln erst durch manuelles Ausführen.
- Regeländerungen wirken beim nächsten automatischen oder manuellen Lauf. Wird ein Zielordner entfernt oder aufgelöst, werden Regeln mit diesem Ziel gelöscht.
- In der Oberfläche lassen sich Regeln anlegen, bearbeiten, aktivieren, deaktivieren und löschen. Fehlerhafte Eingaben und unbekannte Ziele weist die API ab.

Bei der Umstellung bestehender Archive hat der Papierkorb Vorrang. Sonst übernimmt die Migration die zuletzt gespeicherte explizite Zuordnung, dann den ersten verfügbaren Mbox-Importordner und zuletzt die Inbox.

### Frontend-Tests

- **Vitest** prüft das Auswählen und Zurücksetzen des Ordners, den Wechsel von Sortierspalte und Sortierrichtung sowie das Lesen und Schreiben dieser Auswahl in der URL. [Vitest-Dokumentation](https://vitest.dev/guide/)
- **`@playwright/test`** prüft, ob die Ordnerauswahl die passende Nachrichtenliste zeigt, ob die vier Spalten sortierbar sind und ob Ordner, Suche und Sortierung beim Neuladen und nach der Rückkehr aus der Detailansicht wiederhergestellt werden. [Playwright-Dokumentation](https://playwright.dev/docs/intro)

## Thunderbird-Import

Der manuell gestartete Import liest Thunderbird-Mbox-Dateien wie `Inbox` und `Sent` samt Unterordnern in `.sbd`-Verzeichnissen. Als Ziel dient ein vorhandenes POP3-Konto oder ein reines Archivkonto ohne Mailabruf. Der Import öffnet die Quelldateien nur lesend und verarbeitet sie nachrichtenweise. Er nutzt die Mbox-Dateien für die vollständigen Nachrichten und ihren Dateinamen für den Importordner. Der Quellpfad bleibt erhalten, sodass gleichnamige Dateien in verschiedenen Unterordnern unterscheidbar sind.

Bei bytegleichem MIME-Inhalt speichert der Import innerhalb eines Kontos eine Nachricht. Weitere Importe ergänzen ihre Quellen und belassen sie im aktuellen Ordner.

## SQLite-Schema

| Tabellen | Inhalt und Beziehungen |
| --- | --- |
| `accounts` | Stabile Konto-ID, Anzeigename, Kontotyp (`POP3` oder `Archiv`), POP3-Daten (Server, Port, Verschlüsselung, Benutzername, Postfachschlüssel) und optionale SMTP-Daten (Server, Port, Verschlüsselung). Passwörter liegen im Betriebssystem-Tresor. |
| `messages`, `message_raw` | Nachricht je Konto mit Inhaltsfingerabdruck, Betreff, Absender, Empfängern, Maildatum, Zeitpunkt der ersten Archivierung und extrahiertem Text. Für die Listenansicht wird das ursprüngliche Eingangsdatum, soweit verfügbar, zusätzlich als `received_at` vorgesehen. Die vollständige MIME-Nachricht liegt separat als BLOB und wird für den `.eml`-Download geladen. |
| `message_attachment_index`, `message_attachments` | Speichert pro erfasster Nachricht die Anhangsnummern und Dateinamen. Bestehende Originale werden einmal im Hintergrund erfasst. Öffnen und Speichern lesen die Dateiinhalte aus der archivierten Originalmail. |
| `pop3_message_uids` | Ordnet eine UIDL innerhalb ihres Kontos einer archivierten Nachricht zu. Bereits bekannte UIDLs lassen sich vor dem Download nachschlagen. |
| `mbox_sources` | Eine Mbox-Quelle je Konto und Quellpfad. `folder_name` bewahrt den ursprünglichen Dateinamen ohne Endung. `folder_id` verweist auf den Importordner. |
| `message_mbox_sources` | Speichert die Mbox-Quellen einer Nachricht unabhängig von ihrem Ordner. |
| `archive_folders`, `messages.folder_id` | Jede Mail verweist auf genau eine Ordner-ID. `folder_type` speichert das Enum `FolderType` als Integer. `Custom = 0`, `Inbox = 1`, `Sent = 2` und `Trash = 3`. Die drei Systemordner werden bei der Initialisierung angelegt. `retention_days` speichert die optionale Altersgrenze in Tagen; der Papierkorb erhält standardmäßig 90 Tage. Ihre Anzeigenamen können unabhängig davon lokalisiert werden. |
| `deleted_pop3_uids` | Tombstones gelöschter POP3-Nachrichten je Konto, damit alte Nachrichten nach der Altersbereinigung nicht erneut abgerufen werden. |
| `message_reads` | Eine Zuordnung je in MailStorage gelesener Nachricht. |
| `message_search` | FTS5-Trigram-Index über Betreff, Absender, Empfänger und Nachrichtentext für case-insensitive Teiltextsuche. |
| `tags`, `message_tags` | Bearbeitbare Tags je Konto. Eine Nachricht kann mehrere Tags tragen. |
| `address_books`, `contacts`, `address_book_contacts` | Mehrere Adressbücher je Konto. Ein Kontakt enthält Anzeigename und E-Mail-Adresse und kann in mehreren Büchern stehen. |
| `mailing_lists`, `mailing_list_members` | Benannte Verteiler je Konto. Sie enthalten Kontakte desselben Kontos, auch aus verschiedenen Adressbüchern. |
| `mail_rules`, `mail_rule_conditions` | Regeln mit optionalem Zielordner und Gelesen-Aktion, optionaler Kontobindung und Aktivierungszustand. Bedingungen kombinieren Feld, Operator und Vergleichstext. Beim Entfernen eines Ordners entfallen die Regeln mit diesem Ziel. |

Zusammengesetzte Fremdschlüssel mit Konto-ID sichern die Kontogrenzen. Innerhalb eines Kontos sind Inhaltsfingerabdruck, POP3-UIDL und Mbox-Quellpfad jeweils eindeutig. Jede Nachricht-Quell-Zuordnung ist eindeutig. Der Fingerabdruck wird über die ausgelesenen MIME-Bytes gebildet. Bei neuen Nachrichten werden Metadaten, Rohmail, Suchindex und Herkunft gemeinsam in einer Transaktion gespeichert. Das Löschen eines Adressbuchs oder Verteilers entfernt seine Zuordnungen. Das Löschen eines Kontakts entfernt seine Mitgliedschaften. Versionierte SQL-Migrationen legen das Schema an. Kurze Schreibtransaktionen und WAL erlauben Suchabfragen während des Abrufs und Imports. [SQLite FTS5](https://sqlite.org/fts5.html), [SQLite WAL](https://sqlite.org/wal.html)

## Verhalten der ersten Version

- **POP3-Abruf.** Konten erhalten ein eigenes Abrufintervall und werden über POP3 mit TLS und Zertifikatsprüfung bedient. Der Dienst verarbeitet jeweils eine Nachricht und belässt sie auf dem Server. Er speichert die Originalmail als `.eml` und übernimmt sie mit Metadaten, Suchindex und UIDL in SQLite. Er überspringt bereits archivierte UIDLs und nutzt bei Servern ohne UIDL einen Inhaltsfingerabdruck je Konto. Nach dem Parsen wendet er die aktiven Regeln des Kontos und die kontolosen Regeln an und bestimmt den Ordner und den Lesestatus in derselben Transaktion. Ein Abruffehler wird je Konto protokolliert. Bei einem MIME-Parsefehler bleibt die Rohmail abrufbar.
- **Weboberfläche.** Nachrichten kontenübergreifend oder innerhalb eines Kontos suchen, nach Datum, Tags und Ordnern filtern, verschieben, lesen, taggen und als `.eml` herunterladen. Die Ansicht zeigt sicheren Klartext, bei HTML-Mails den extrahierten Text. Anhänge lassen sich einzeln oder gebündelt herunterladen.
- **Altersgrenzen.** Der Retention-Worker prüft stündlich alle Ordner mit Altersgrenze und löscht überschrittene Mails samt Rohmail, Anhängen, Lesestatus, Suchindex und Zuordnungen in Batches. Für POP3-Nachrichten bleibt die UIDL als Tombstone erhalten. Ohne Altersgrenze bleibt ein Ordner unberührt. Die Datenbank läuft mit `auto_vacuum = INCREMENTAL`; nach Löschungen führt der Worker `PRAGMA incremental_vacuum` aus und gibt freie Seiten an das Dateisystem zurück.
- **Adressbücher und Verteiler.** Kontakte, Bücher und Verteiler pro Konto anlegen, bearbeiten und löschen. Die erste Version umfasst Empfängergruppen zur Verwaltung. Volltextsuche in Anhängen liegt außerhalb dieser Version.

## Abnahme

1. **Veröffentlichung prüfen.** Den Veröffentlichungsordner auf das Windows-Zielsystem mit installierter ASP.NET-Core-10-Laufzeit kopieren und `MailStorage.exe` starten. Im selben Prozess die Erreichbarkeit über Kestrel und den Start des Workers prüfen. Die Anwendung muss eine SQLite-Datei anlegen, die mitgelieferten Migrationen ausführen und einen FTS5-Treffer liefern. Den automatischen Dienststart nach einem Neustart und das geordnete Beenden während eines laufenden Abrufs kontrollieren.
2. **Abruf und Speicherung prüfen.** Mehrere Konten, wiederholte Abrufe, Server ohne UIDL, fehlerhafte MIME-Nachrichten und unterbrochene Schreibvorgänge testen. Ein Fehler eines Kontos darf die übrigen Abrufe nicht blockieren. Suchergebnisse und `.eml`-Downloads müssen zum Archivbestand passen.
3. **Weboberfläche und API prüfen.** Links `Haus` auswählen und rechts die passenden Mails nach Eingangsdatum, Betreff und Absender jeweils auf- und absteigend sortieren. Suche hinzufügen, die Seite neu laden und den gewählten Ordner prüfen. Eine Mail verschieben und prüfen, dass sie aus dem Quellordner verschwindet. Die Rückkehr aus der Detailansicht bei schmalem Fenster prüfen. Suche, Abrufstatus und Kontaktpflege während eines laufenden Abrufs prüfen. Kontogrenzen bei Tags und Verteilerzuordnungen testen. Geschützte API-Endpunkte und den `.eml`-Download auch direkt aufrufen und prüfen, dass der Zugriff ohne Anmeldung abgewiesen wird.
4. **Mbox-Import prüfen.** Leere Mbox-Dateien, verschachtelte Ordner und gleichnamige Dateien in verschiedenen Unterordnern abdecken. Dieselbe bytegleiche Nachricht aus `Inbox` und `Sent` importieren und einen Archiveintrag mit einem Ordner und beiden Importquellen prüfen. Die Mail verschieben, erneut importieren und den Ordner sowie den `.eml`-Download prüfen.
5. **Regeln prüfen.** Aus einer Mail einen Entwurf öffnen und Adressen, Betreff und ausgewählten Mailtext übernehmen. Regeln mit Groß- und Kleinschreibung sowie Kontobindung anlegen und neue POP3-Nachrichten abrufen. Prüfen, dass bei mehreren Zielen der Papierkorb oder der erste passende Zielordner gewinnt und Gelesen-Markierungen weiter greifen. Deaktivierte Regeln und Mbox-Importe ebenfalls prüfen. Eine Regel ändern oder löschen und sicherstellen, dass bestehende Zuordnungen bleiben und nur künftige Nachrichten betroffen sind. Auflösen und Entfernen eines Zielordners prüfen.
6. **Altersgrenzen prüfen.** Standardgrenze des Papierkorbs von 90 Tagen und eine eigene Grenze für einen weiteren Ordner prüfen. Alte Mails werden gelöscht, jüngere Mails, Mails ohne Datum und Mails in Ordnern ohne Grenze bleiben erhalten. Suchindex, Anhänge und Lesestatus gelöschter Mails sind bereinigt; erneuter POP3-Abruf legt gelöschte Nachrichten nicht wieder an. Eine Grenze entfernen und prüfen, dass der Ordner danach unberührt bleibt.
7. **Serverseitige POP3-Aufbewahrung prüfen.** Mit einem Testpostfach Mails vor, auf und nach der Grenze prüfen. Prüfen, dass der Bereinigungsdienst neue alte Mails lokal speichert, bevor er sie vom Server entfernt. Einen Verbindungsabbruch und das Abschalten der Altersgrenze ebenfalls prüfen.
