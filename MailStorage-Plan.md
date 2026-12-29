# MailStorage mit .NET 10 und Kestrel

## Architektur und Betrieb

MailStorage baut auf dem vorhandenen ASP.NET-Core-Projekt für .NET 10 auf. Kestrel liefert die statischen HTML-, CSS- und JavaScript-Dateien der Weboberfläche und stellt die ASP.NET Core Minimal APIs unter `/api` bereit. Im selben Prozess ruft `EmailFetcher` die Mails mit MailKit per POP3 ab. Der Worker wird für mehrere Konten mit eigenen Abrufintervallen erweitert. API, Worker und manueller Mbox-Import nutzen dieselbe Archivspeicherung in SQLite. [ASP.NET Core Hosted Services](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/host/hosted-services?view=aspnetcore-10.0)

Die Anwendung wird frameworkabhängig in einem Veröffentlichungsordner bereitgestellt (`SelfContained=false`). Der Ordner enthält die startbare EXE und ihre Abhängigkeiten, einschließlich der nativen SQLite-Bibliotheken. SQL-Migrationen, statische Webdateien und Lizenzhinweise werden mitgeliefert. Auf dem Zielsystem muss die ASP.NET-Core-10-Laufzeit installiert sein. [Veröffentlichungsarten in .NET](https://learn.microsoft.com/en-us/dotnet/core/deploying/)

Erstes Betriebsziel ist Windows. `MailStorage.exe` lässt sich direkt starten oder mit der vorhandenen Windows-Dienstintegration automatisch beim Hochfahren ausführen. Die SQLite-Datenbank liegt im Verzeichnis `EmailFetcher:StoragePath` aus `appsettings.json`. Ein absoluter Pfad gilt direkt, ein relativer Pfad bezieht sich auf den Anwendungsordner. Geschützte Konfiguration und Logs bleiben außerhalb der ausführbaren Datei. Kestrel bindet standardmäßig an `127.0.0.1`. Für den Zugriff aus dem Heimnetz wird ein HTTPS-Endpunkt mit Zertifikat in Kestrel konfiguriert. Für die erste Version ist ein Web-Login mit Zugriff auf alle eingerichteten Konten vorgesehen.

### POP3-Zugang

`appsettings.Local.json` enthält Server, Port, Transportverschlüsselung und den Kontonamen. Die Datei ist lokal und wird vom Publish ausgeschlossen. Das Passwort wird per `--set-pop3-password` direkt im jeweiligen Betriebssystem-Tresor gespeichert. Windows verwendet die Anmeldeinformationsverwaltung, macOS die Keychain und Linux den Secret Service über `secret-tool` mit GNOME Keyring oder KWallet als Anbieter. Da der Tresor an den Betriebssystembenutzer gebunden ist, verwendet der laufende MailStorage-Prozess das Benutzerkonto, unter dem das Passwort hinterlegt wurde.

`--test-pop3` meldet sich an und liest bei einem gefüllten Postfach eine Nachricht probeweise. Der Test gibt nur Status und Anzahl aus. Beide Abrufpfade belassen die Nachrichten auf dem POP3-Server. WEB.DE verwendet `pop3.web.de:995` mit TLS und erfordert die Freigabe des POP3-Zugriffs im Postfach. [WEB.DE-Serverdaten](https://hilfe.web.de/pop-imap/pop3/serverdaten.html) · [POP3 aktivieren](https://hilfe.web.de/email/einstellungen/pop3-imap-einschalten.html)

Der Postausgang verwendet `EmailSender` mit Server, Port und TLS-Einstellung aus `appsettings.Local.json`. Absender und Passwort stammen vom eingerichteten Mailkonto. `EmailFetcher:Enabled=false` pausiert den POP3-Abruf und lässt die Kontokonfiguration für den Versand verfügbar.

## Weboberfläche und HTTP-API

Die Oberfläche verwendet Lit 3 für Web Components in TypeScript. Die Archivansicht hält den Zustand für Flag, Suche, Sortierung und ausgewählte Nachricht. TypeScript beschreibt die API-Payloads, Nachrichtenmodelle und Einstellungen. Vite dient als Entwicklungsserver und baut die HTML-, CSS- und JavaScript-Dateien für den .NET-Veröffentlichungsordner. Auf dem Zielsystem liefert Kestrel die fertigen Dateien aus. Die Oberfläche ruft die API per `fetch()` unter derselben Adresse auf. [Lit mit TypeScript und Vite](https://lit.dev/docs/v3/tools/development/) · [Vite-Bereitstellung](https://vite.dev/guide/static-deploy.html)

In der CI läuft `tsc --noEmit` als eigener Schritt. Vite übersetzt TypeScript zu JavaScript, die Typprüfung übernimmt der TypeScript-Compiler. [TypeScript in Vite](https://vite.dev/guide/features.html#typescript)

### Archivansicht

- **Die Inbox ist die Startansicht.** Sie zeigt Mails mit dem Flag `Inbox` und Mails ohne Flag. Neue POP3-Mails erscheinen dort nach dem Abruf. Ein Klick in der Seitenleiste aktiviert das gewählte Flag.
- **Rechts steht die Nachrichtenliste zum gewählten Flag.** Sie zeigt 25 Mails pro Seite in kompakten, einzeiligen Zeilen. Die Spalten **Eingangsdatum**, **Betreff**, **Absender** und **Größe** sind über ihre Überschriften auf- und absteigend sortierbar. Die Größe entspricht der Bytezahl der Originalmail. Die Spaltenköpfe bleiben beim Scrollen sichtbar. Standardmäßig erscheinen die neuesten Eingänge oben. Der Betreff ungelesener Mails ist fett. Die Liste verwendet dieselbe Hintergrundfarbe wie die linke Leiste.
- Die Suchleiste steht oberhalb von Flag-Liste und Nachrichtenliste. Die Textsuche lässt sich mit dem aktuell gewählten Flag kombinieren.
- Eine Mail lässt sich auf ein Flag in der Seitenleiste ziehen. Die Zuordnung wird zusätzlich gespeichert. Ziehen auf den Papierkorb verschiebt die Mail dorthin. Die Detailansicht bietet für Flags auch eine Auswahlliste.
- Unter „Flags verwalten“ lassen sich Flags anlegen. Ein Rechtsklick auf ein Flag bietet Umbenennen, Auflösen und Entfernen an. Beim Auflösen gehen alle Zuordnungen an das gewählte Ziel-Flag. Ist der Papierkorb das Ziel, werden die Mails dorthin verschoben. Das bisherige Flag verschwindet, die Mails und ihre Importherkunft bleiben im Archiv.
- Die Reihenfolge links lässt sich am Ziehgriff ändern und wird in SQLite gespeichert. Die Inbox ist ein festes Ziel für Mails ohne Flag und zum Auflösen anderer Flags. Der Papierkorb hat eine feste Position. Neben dem Namen steht die Mailanzahl im Format „ungelesen / gesamt“.
- Ein Klick auf eine Mail öffnet ihre Detailansicht im rechten Bereich und markiert die Mail nach dem Laden als gelesen. Weblinks und Mailadressen mit `mailto:` sind im Klartext anklickbar. „Löschen“ verschiebt die Mail in den Papierkorb. Beim Zurückgehen bleiben Flag, Suche und Sortierung erhalten. Bei schmalem Fenster lässt sich die Flag-Liste einblenden.
- Das Kontextmenü einer Mailzeile bietet Gelesen- oder Ungelesen-Markierung, Antworten und Weiterleiten. Antworten und Weiterleitungen werden in MailStorage bearbeitet und per SMTP gesendet. Beim Weiterleiten werden die Anhänge der Originalmail mitgesendet.
- Die Detailansicht zeigt Anhänge als kompakte Sticker mit Dateityp-Icon und Dateinamen aus dem Metadatenindex. Die Sticker brechen je nach Fensterbreite auf mehrere Zeilen um. Öffnen und Speichern stehen im Kontextmenü des jeweiligen Stickers. „Alle als ZIP speichern“ legt jeden Anhang als eigene Datei ins ZIP. Angehängte ZIP-Dateien bleiben darin unverändert.
- Die Sticker-Icons sind 16 × 16 Pixel groß. Unter Windows stammen sie aus der Dateizuordnung des Systems und werden anhand der Dateiendung zwischengespeichert. Andere Systeme oder fehlende Dateizuordnungen verwenden die eingebauten Symbole.

Der Papierkorb ist links als eigener Ordner erreichbar. Verschobene Nachrichten sind dort lesbar und als `.eml` abrufbar. Inbox, Flag-Ansichten und deren Textsuche zeigen nur aktive Nachrichten. Innerhalb des Papierkorbs sucht das Suchfeld in den verschobenen Nachrichten.

Gleichnamige Importflags erscheinen in der Liste einmal. «Haus» findet damit alle Nachrichten mit diesem Flag innerhalb der aktuellen Kontoauswahl. Jede Nachricht erscheint höchstens einmal in der Ergebnisliste, auch wenn sie aus mehreren gleichnamigen Mbox-Dateien importiert wurde.

Aktives Flag, Textsuche und Sortierung stehen in der URL. Beim Neuladen stellt die Oberfläche diese Auswahl wieder her. Fehlt bei einer Mail das ursprüngliche Eingangsdatum, verwendet die Liste ersatzweise das Maildatum. Nachrichten ohne beide Datumswerte stehen bei Datumssortierung am Ende.

### API

Änderungen an Tags, Kontakten, Adressbüchern, Verteilern und Regeln laufen ebenfalls über die API. Der Zugriff auf Konten und Archivdaten erfordert eine Anmeldung. Das gilt auch für den `.eml`-Download.

| Beispiel | Ergebnis |
| --- | --- |
| `GET /api/flags` | Inbox, weitere Flags und Papierkorb mit Nachrichtenzahlen. |
| `POST /api/flags`, `PUT /api/flags/42`, `DELETE /api/flags/42` | Legt ein Flag an, benennt es um oder entfernt es aus der Flag-Liste und von den Nachrichten. |
| `PUT /api/flags/order` | Speichert die Reihenfolge der Flags. |
| `POST /api/flags/42/dissolve` | Überträgt die Zuordnungen an `targetId` oder verschiebt mit `trash: true` die Mails in den Papierkorb. Entfernt anschließend das ursprüngliche Flag. |
| `GET /api/messages?flag=Haus&sort=receivedAt&direction=desc` | Nachrichten zum Flag als JSON. Textsuche, Konto, Datum und Tags können die Auswahl weiter einschränken. |
| `GET /api/messages/42` | Nachrichtendetails mit Klartext, Flags und Anhangsmetadaten. |
| `GET /api/accounts` | Konten und Status des letzten Abrufs als JSON. |
| `GET /api/messages/42/eml` | Originalnachricht als `.eml`-Download. |
| `GET /api/messages/42/attachments/1` | Öffnet einen Anhang im Browser, sofern der Dateityp unterstützt wird. `?download=true` speichert ihn als Datei. |
| `GET /api/messages/42/attachments.zip` | Lädt alle Anhänge der Nachricht in einem ZIP herunter. |
| `PUT /api/messages/42/flags` | Setzt das übergebene vorhandene Flag zusätzlich an der Nachricht. |
| `PUT /api/messages/42/read` | Speichert, dass die Nachricht in MailStorage gelesen wurde. |
| `DELETE /api/messages/42/read` | Markiert die Mail als ungelesen. |
| `GET /api/messages/42/compose/reply`, `GET /api/messages/42/compose/forward` | Bereitet Antwort oder Weiterleitung im Editor vor. |
| `POST /api/messages/42/compose/reply`, `POST /api/messages/42/compose/forward` | Sendet den bearbeiteten Inhalt per SMTP. |
| `PUT /api/messages/42/trash` | Verschiebt die Nachricht in den Papierkorb, dessen Liste über `GET /api/messages?trash=true` abrufbar ist. |
| `GET /api/rules` | Regeln mit Bedingungen, Aktionen, Kontobindung und Aktivierungszustand. |
| `POST /api/rules`, `PUT /api/rules/7`, `DELETE /api/rules/7` | Legt eine Regel an, ändert sie oder löscht sie. |
| `POST /api/rules/7/execute` | Wendet eine Regel auf vorhandene aktive Mails an und meldet die Anzahl der Änderungen. |

Die API sortiert die gesamte Trefferliste. `sort` akzeptiert `receivedAt`, `subject`, `sender` und `sizeBytes`. `direction` akzeptiert `asc` und `desc`. Bei gleichem Sortierwert entscheidet die Nachrichten-ID über die Reihenfolge. Mails ohne Größenangabe stehen bei der Sortierung nach Größe jeweils am Ende.

### Regeln

- Regeln stehen in der Oberfläche unter „Regeln verwalten“ und über die API zur Verfügung. Eine Regel hat einen Namen, mindestens eine Aktion, einen Aktivierungszustand und wahlweise eine Kontobindung. Ohne Kontobindung gilt sie für alle Konten.
- Das Kontextmenü einer Regelzeile bietet Aktivieren oder Deaktivieren, Ausführen, Bearbeiten und Löschen. „Ausführen“ berücksichtigt die gespeicherte Kontobindung und wendet auch deaktivierte Regeln einmalig an.
- Eine Regel enthält mindestens eine Bedingung. Bedingungstypen sind Absender, Empfänger und Betreff. Textvergleiche ignorieren Groß- und Kleinschreibung. Für Absender und Empfänger gilt der Operator `addressOrDomain`: er trifft die vollständige Adresse oder eine Domainangabe nach dem `@` (auch mit führendem `@`). Für den Betreff stehen `contains` und `startsWith` zur Verfügung. Innerhalb einer Regel müssen alle Bedingungen erfüllt sein.
- Beim automatischen Anwenden auf neue POP3-Nachrichten und bei „Ausführen“ kann eine Regel ein Ziel-Flag setzen, in den Papierkorb verschieben und als gelesen markieren. „Als gelesen markieren“ lässt sich allein oder gemeinsam mit einem Ziel verwenden. Mehrere passende Regeln können Flags ergänzen. Bei Mbox-Importen wirken Regeln erst durch manuelles Ausführen.
- Regeländerungen wirken beim nächsten automatischen oder manuellen Lauf. Bereits gesetzte Flags bleiben erhalten. Wird ein Ziel-Flag entfernt oder aufgelöst, werden Regeln mit diesem Ziel gelöscht. Die Inbox ist ein Auffangordner für Mails ohne Flag.
- In der Oberfläche lassen sich Regeln anlegen, bearbeiten, aktivieren, deaktivieren und löschen. Fehlerhafte Eingaben und unbekannte Ziele weist die API ab.

### Frontend-Tests

- **Vitest** prüft das Auswählen und Zurücksetzen eines Flags, den Wechsel von Sortierspalte und Sortierrichtung sowie das Lesen und Schreiben dieser Auswahl in der URL. [Vitest-Dokumentation](https://vitest.dev/guide/)
- **`@playwright/test`** prüft, ob die Flag-Auswahl die passende Nachrichtenliste zeigt, ob die drei Spalten sortierbar sind und ob Flag, Suche und Sortierung beim Neuladen und nach der Rückkehr aus der Detailansicht wiederhergestellt werden. [Playwright-Dokumentation](https://playwright.dev/docs/intro)

## Thunderbird-Import

Der manuell gestartete Import liest Thunderbird-Mbox-Dateien wie `Inbox` und `Sent` samt Unterordnern in `.sbd`-Verzeichnissen. Als Ziel dient ein vorhandenes POP3-Konto oder ein reines Archivkonto ohne Mailabruf. Der Import öffnet die Quelldateien nur lesend und verarbeitet sie nachrichtenweise. Er nutzt die Mbox-Dateien für die vollständigen Nachrichten und ihren Dateinamen für das Importflag. Aus `Inbox` wird so das Flag `Inbox`, aus `Sent` das Flag `Sent`. Der Pfad bleibt als Herkunft erhalten, sodass gleichnamige Dateien in verschiedenen Unterordnern unterscheidbar sind.

Liegt dieselbe Nachricht innerhalb eines Kontos in mehreren Mbox-Dateien, bekommt sie alle zugehörigen Importflags. Die Rohmail wird bei bytegleichem MIME-Inhalt einmal gespeichert. Ein erneuter Import derselben Quelle ergänzt neue Nachrichten und Zuordnungen.

## SQLite-Schema

| Tabellen | Inhalt und Beziehungen |
| --- | --- |
| `accounts` | Stabile Konto-ID, Anzeigename und Kontotyp (`POP3` oder `Archiv`). Der POP3-Postfachschlüssel ordnet Server und Benutzer dem passenden Archivkonto zu. Passwörter liegen im Betriebssystem-Tresor. |
| `messages`, `message_raw` | Nachricht je Konto mit Inhaltsfingerabdruck, Betreff, Absender, Empfängern, Maildatum, Zeitpunkt der ersten Archivierung und extrahiertem Text. Für die Listenansicht wird das ursprüngliche Eingangsdatum, soweit verfügbar, zusätzlich als `received_at` vorgesehen. Die vollständige MIME-Nachricht liegt separat als BLOB und wird für den `.eml`-Download geladen. |
| `message_attachment_index`, `message_attachments` | Speichert pro erfasster Nachricht die Anhangsnummern und Dateinamen. Bestehende Originale werden einmal im Hintergrund erfasst. Öffnen und Speichern lesen die Dateiinhalte aus der archivierten Originalmail. |
| `pop3_message_uids` | Ordnet eine UIDL innerhalb ihres Kontos einer archivierten Nachricht zu. Bereits bekannte UIDLs lassen sich vor dem Download nachschlagen. |
| `mbox_sources` | Eine Mbox-Quelle je Konto und Quellpfad. `flag_name` bewahrt den ursprünglichen Dateinamen ohne Endung. `flag_id` verweist auf das verwaltete Flag. |
| `message_mbox_sources` | Ordnet Nachrichten ihren Mbox-Quellen zu. Eine Nachricht kann mehrere Quellen und damit mehrere Importflags haben. |
| `archive_flags`, `message_flag_assignments`, `message_flags` | Stabile Flags und manuelle Zuordnungen. Die Sicht liefert pro Nachricht jedes Flag einmal, unabhängig davon, ob es aus dem Import oder aus einer manuellen Zuordnung stammt. |
| `message_reads` | Eine Zuordnung je in MailStorage gelesener Nachricht. |
| `message_trash` | Eine Zuordnung je in den Papierkorb verschobener Nachricht. Rohdaten und ursprüngliche Zuordnungen bleiben erhalten. |
| `message_search` | FTS5-Volltextindex über Betreff, Absender, Empfänger und Nachrichtentext. |
| `tags`, `message_tags` | Bearbeitbare Tags je Konto. Eine Nachricht kann mehrere Tags tragen. |
| `address_books`, `contacts`, `address_book_contacts` | Mehrere Adressbücher je Konto. Ein Kontakt enthält Anzeigename und E-Mail-Adresse und kann in mehreren Büchern stehen. |
| `mailing_lists`, `mailing_list_members` | Benannte Verteiler je Konto. Sie enthalten Kontakte desselben Kontos, auch aus verschiedenen Adressbüchern. |
| `flag_rules`, `flag_rule_conditions` | Konfigurierbare Regeln mit Ziel-Flag oder Papierkorb, optionaler Aktion zum Gelesen-Markieren, optionaler Kontobindung und Aktivierungszustand. Bedingungen tragen Typ (`sender`, `recipient`, `subject`), Operator (`addressOrDomain`, `contains`, `startsWith`) und Vergleichstext. Das Löschen eines Ziel-Flags entfernt seine Regeln. |

Zusammengesetzte Fremdschlüssel mit Konto-ID sichern die Kontogrenzen. Innerhalb eines Kontos sind Inhaltsfingerabdruck, POP3-UIDL und Mbox-Quellpfad jeweils eindeutig. Jede Nachricht-Quell-Zuordnung ist eindeutig. Der Fingerabdruck wird über die ausgelesenen MIME-Bytes gebildet. Bei neuen Nachrichten werden Metadaten, Rohmail, Suchindex und Herkunft gemeinsam in einer Transaktion gespeichert. Das Löschen eines Adressbuchs oder Verteilers entfernt seine Zuordnungen. Das Löschen eines Kontakts entfernt seine Mitgliedschaften. Versionierte SQL-Migrationen legen das Schema an. Kurze Schreibtransaktionen und WAL erlauben Suchabfragen während des Abrufs und Imports. [SQLite FTS5](https://sqlite.org/fts5.html), [SQLite WAL](https://sqlite.org/wal.html)

## Verhalten der ersten Version

- **POP3-Abruf.** Konten erhalten ein eigenes Abrufintervall und werden über POP3 mit TLS und Zertifikatsprüfung bedient. Der Dienst verarbeitet jeweils eine Nachricht und belässt sie auf dem Server. Er speichert die Originalmail als `.eml` und übernimmt sie mit Metadaten, Suchindex und UIDL in SQLite. Er überspringt bereits archivierte UIDLs und nutzt bei Servern ohne UIDL einen Inhaltsfingerabdruck je Konto. Nach dem Parsen wendet er die aktiven Regeln des Kontos und die kontolosen Regeln an und setzt passende Flags in derselben Transaktion. Ein Abruffehler wird je Konto protokolliert. Bei einem MIME-Parsefehler bleibt die Rohmail abrufbar.
- **Weboberfläche.** Nachrichten kontenübergreifend oder innerhalb eines Kontos suchen, nach Datum, Tags und Importflags filtern, lesen, taggen und als `.eml` herunterladen. Die Ansicht zeigt sicheren Klartext, bei HTML-Mails den extrahierten Text. Anhänge lassen sich einzeln oder gebündelt herunterladen.
- **Adressbücher und Verteiler.** Kontakte, Bücher und Verteiler pro Konto anlegen, bearbeiten und löschen. Die erste Version umfasst Empfängergruppen zur Verwaltung. Volltextsuche in Anhängen liegt außerhalb dieser Version.

## Abnahme

1. **Veröffentlichung prüfen.** Den Veröffentlichungsordner auf das Windows-Zielsystem mit installierter ASP.NET-Core-10-Laufzeit kopieren und `MailStorage.exe` starten. Im selben Prozess die Erreichbarkeit über Kestrel und den Start des Workers prüfen. Die Anwendung muss eine SQLite-Datei anlegen, die mitgelieferten Migrationen ausführen und einen FTS5-Treffer liefern. Den automatischen Dienststart nach einem Neustart und das geordnete Beenden während eines laufenden Abrufs kontrollieren.
2. **Abruf und Speicherung prüfen.** Mehrere Konten, wiederholte Abrufe, Server ohne UIDL, fehlerhafte MIME-Nachrichten und unterbrochene Schreibvorgänge testen. Ein Fehler eines Kontos darf die übrigen Abrufe nicht blockieren. Suchergebnisse und `.eml`-Downloads müssen zum Archivbestand passen.
3. **Weboberfläche und API prüfen.** Links `Haus` auswählen und rechts die passenden Mails nach Eingangsdatum, Betreff und Absender jeweils auf- und absteigend sortieren. Suche hinzufügen, die Seite neu laden und über „Alle Nachrichten“ den Flag-Filter zurücksetzen. Gleichnamige Flags aus mehreren Quellen und die Rückkehr aus der Detailansicht bei schmalem Fenster prüfen. Suche, Abrufstatus und Kontaktpflege während eines laufenden Abrufs prüfen. Kontogrenzen bei Tags und Verteilerzuordnungen testen. Geschützte API-Endpunkte und den `.eml`-Download auch direkt aufrufen und prüfen, dass der Zugriff ohne Anmeldung abgewiesen wird.
4. **Mbox-Import prüfen.** Leere Mbox-Dateien, verschachtelte Ordner und gleichnamige Dateien in verschiedenen Unterordnern abdecken. Dieselbe bytegleiche Nachricht aus `Inbox` und `Sent` importieren und beide Flags an einem Archiveintrag prüfen. Import abbrechen, wiederholen und prüfen, dass jede Zuordnung nur einmal gespeichert ist. Den Filter nach Importflags und die Vollständigkeit des `.eml`-Downloads testen.
5. **Regeln prüfen.** Regeln für Absender, Empfänger und Betreff mit Groß- und Kleinschreibung sowie Kontobindung anlegen und neue POP3-Nachrichten abrufen. Prüfen, dass treffende Regeln ihre Flags in derselben Transaktion setzen, mehrere Regeln kumulieren, deaktivierte Regeln nicht wirken und Mbox-Importe unverändert bleiben. Eine Regel ändern oder löschen und sicherstellen, dass bestehende Zuordnungen bleiben und nur künftige Nachrichten betroffen sind. Auflösen und Entfernen eines Ziel-Flags prüfen.
