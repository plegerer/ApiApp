# ApiApp

## Fakturierung

`POST /api/invoices?year=2027&final=true` nimmt mit dem Header `X-API-KEY` ein JSON-Array entgegen:

```json
[
	{
		"customerNumber": "OG-123",
		"zvr": "010093403",
		"geschaeftstelle_vorname": "Anna",
		"geschaeftstelle_nachname": "Beispiel",
		"geschaeftstelle_email": "anna@example.org",
		"name": "Ortsgruppe Beispiel",
		"street": "Hauptstrasse 12",
		"postalCode": "1010",
		"city": "Wien",
		"country": "AT",
		"iban": "AT...",
		"bic": "RLNWATWWWRN",
		"accountHolder": "Ortsgruppe Beispiel",
		"o": 3,
		"ao": 2,
		"a": 1,
		"e": 0,
		"j": 5,
		"meldejahr": 2026,
		"befreit_bis": null
	}
]
```

`year` ist verpflichtend; nur `final=true` finalisiert die Rechnung, ansonsten wird ein Entwurf erstellt. `customerNumber`, `zvr`, `name`, Anschrift, `country` und `meldejahr` sind verpflichtend; Mengen müssen nichtnegative ganze Zahlen sein. `iban`, `bic`, `accountHolder`, `geschaeftstelle_vorname`, `geschaeftstelle_nachname`, `geschaeftstelle_email` und `befreit_bis` sind optional und dürfen `null` sein. `befreit_bis` ist ein Jahr. Der ZVR wird auf FreeFinance-Attribut 1, Geschäftsstelle auf Vorname/Nachname/E-Mail und die BIC auf das entsprechende Kundenfeld geschrieben. `country` ist der FreeFinance-Ländercode, z. B. `AT`. Straße und Hausnummer werden gemeinsam in `street` übergeben. Ist `befreit_bis` gesetzt und mindestens so groß wie `meldejahr`, wird keine Rechnung angelegt; der Workflow meldet stattdessen Erfolg mit Betrag `0`. Die Antwort `202` enthält pro Eintrag `id` und `status` (`queued` oder `error`); `queued` bestätigt nur die Aufnahme in den Workflow.

Der Worker gleicht den Kunden anhand der exakten Kundennummer ab und erhält beim Update die übrigen Kundendaten. Er löst die Artikel `<year>-990` bis `<year>-995` anhand ihrer Artikelnummer auf. Die Mindestmenge 15 berücksichtigt O, AO, A und E, nicht J. Entscheidend für die Zahlungsbedingung ist das Eingangsdatum in der Zeitzone Europe/Vienna: Vor dem 31.12. des Rechnungsjahres gilt `Kopfquote` mit Fälligkeit am 31.12.; ab diesem Tag gilt `Sofort` mit Fälligkeit am Eingangsdatum. Die Zahlungskonditionen müssen in FreeFinance so konfiguriert sein, dass das zurückgegebene Fälligkeitsdatum übereinstimmt. Belegkreis `MB-Kopfquoten`, Layout `VorlageOhneUSt` und die verwendeten Artikel müssen vorhanden und eindeutig sein. Das Layout wird laut FreeFinance erst bei der Finalisierung angewendet.

Nach erfolgreicher Erstellung sendet der Worker einen POST an `INVOICE_RESULT_URL`:

```json
{ "zvr": "000000001", "year": 2027, "amount": 123.45, "success": true }
```

Dies gilt auch für Entwürfe. Der Header `Idempotency-Key` identifiziert die Rückmeldung; `INVOICE_RESULT_KEY` wird als `X-API-KEY` mitgesendet und ist erforderlich. Die Nachrichten enthalten zusätzlich Rechnungs-ID und Entwurfs-/Finalisierungsstatus. Der Rückmelde-Endpunkt muss HTTP 2xx zurückgeben. Zwischen zwei Rückmelde-Aufrufen (auch Wiederholungen) liegt mindestens 1 Sekunde.

### Konfiguration

In beiden Anwendungen sind `SERVICEBUS_CONNECTION_STRING` und `BLOB_CONNECTION_STRING` erforderlich; die API benötigt außerdem `X-API-KEY`. Für den Worker:

- `FREEFINANCE_BASE_URL`: API-Basis einschließlich `/api/2.0`, z. B. `https://demo.freefinance.at/api/2.0`.
- `FREEFINANCE_CLIENT_ID`: numerische FreeFinance-Mandanten-ID aus dem API-Pfad, nicht die API-Client-ID.
- `FREEFINANCE_OAUTH_CLIENT_ID`, `FREEFINANCE_OAUTH_CLIENT_SECRET`: API-Client-ID und Secret des Technical Users. Den Technical User in FreeFinance unter „Mein Profil“ → „Benutzer & Berechtigung“ → „Verbundene Geräte“ erstellen und seine Berechtigungen auf das Erforderliche beschränken. Der Worker ermittelt den Token-Endpunkt über `/auth/issuer` und erneuert das Access-Token automatisch.
- `INVOICE_RESULT_URL`: vollständige HTTPS-Adresse des Rückmelde-Endpunkts.
- `INVOICE_RESULT_KEY`: API-Schlüssel für den `X-API-KEY`-Header der Rückmeldung.

Die Service-Bus-Queues `upsert-invoice-customer-command`, `create-invoice-command` und `invoice-posted-event` müssen vorab angelegt werden. Die zugehörigen Blob-Container werden bei Bedarf erstellt; die Topologie definiert zusätzlich das Archiv `invoice-result-posted-event`. Eingangs-, Zwischen- und Callback-Ergebnisse werden als typisierte Envelopes archiviert und über den Bus weitergegeben; das Callback-Ergebnis wird vor dem externen POST archiviert. Fehlgeschlagene Nachrichten werden erneut zugestellt und bei Überschreiten der Service-Bus-Zustellgrenze in die Dead-Letter-Queue verschoben; diese muss überwacht werden.

Die Verarbeitung ist mindestens einmal, nicht garantiert genau einmal: Eine stabile interne Referenz erlaubt das Wiederfinden einer bereits angelegten Rechnung bei Wiederholungen, verhindert aber keine Duplikate bei gleichzeitiger Verarbeitung oder verzögerter Sichtbarkeit in FreeFinance. Der Rückmelde-Endpunkt sollte `Idempotency-Key` unterstützen. Auch ein erneuter HTTP-Batchaufruf erzeugt neue Aufträge; vor Wiederholung eines teilweise fehlgeschlagenen Aufrufs müssen die Ergebnisse geprüft werden.

Lokaler Mocktest nach dem Build: `dotnet build WorkerApp/WorkerApp.fsproj && dotnet fsi tests/InvoiceWorkflow.fsx`. Für einen vollständigen End-to-End-Test werden FreeFinance, Azure Service Bus, Blob Storage und der konfigurierte Rückmelde-Endpunkt benötigt.