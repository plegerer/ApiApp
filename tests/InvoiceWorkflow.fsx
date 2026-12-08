#r "../WorkerApp/bin/Debug/net10.0/Newtonsoft.Json.dll"
#r "../WorkerApp/bin/Debug/net10.0/Thoth.Json.Net.dll"
#r "../WorkerApp/bin/Debug/net10.0/Shared.dll"
#r "../WorkerApp/bin/Debug/net10.0/WorkerApp.dll"

open System
open System.Net
open System.Net.Sockets
open System.Text
open System.Threading.Tasks
open Newtonsoft.Json.Linq
open Shared.Messaging
open Thoth.Json.Net

let assertEqual expected actual =
    if expected <> actual then failwithf "Expected %A, got %A" expected actual

let nullableInput =
    """[{"customerNumber":"OG0011","zvr":"010093403","geschaeftstelle_vorname":null,"geschaeftstelle_nachname":null,"geschaeftstelle_email":"info@example.org","name":"Ortsgruppe","street":"Fischauer Straße 39","postalCode":"2721","city":"Brunn an der Schneebergbahn","country":"AT","iban":null,"bic":"RLNWATWWWRN","accountHolder":null,"o":5,"ao":16,"a":0,"e":0,"j":0,"meldejahr":2026,"befreit_bis":null}]"""
let nullableCustomer =
    match Decode.fromString (Decode.list InvoiceCustomer.decoder) nullableInput with
    | Ok [ value ] -> value
    | Ok _ -> failwith "Expected one decoded customer"
    | Error error -> failwith error
assertEqual None nullableCustomer.iban
assertEqual None nullableCustomer.accountHolder
assertEqual None nullableCustomer.befreitBis

let customer : InvoiceCustomer =
        { customerNumber = "OG-1"; zvr = "010093403"; officeFirstName = Some "Anna";
            officeLastName = Some "Beispiel"; officeEmail = Some "anna@example.org";
            name = "Ortsgruppe"; street = "Hauptstrasse 5"; postalCode = "1010";
            city = "Wien"; country = "Österreich"; iban = None; bic = Some "RLNWATWWWRN";
            accountHolder = None; o = 3; ao = 2; a = 1; e = 0; j = 5;
            meldejahr = 2027; befreitBis = None }

let socket = new TcpListener(IPAddress.Loopback, 0)
socket.Start()
let port = (socket.LocalEndpoint :?> IPEndPoint).Port
socket.Stop()
let listener = new HttpListener()
listener.Prefixes.Add($"http://127.0.0.1:{port}/")
listener.Start()
Environment.SetEnvironmentVariable("FREEFINANCE_BASE_URL", $"http://127.0.0.1:{port}/api/2.0")
Environment.SetEnvironmentVariable("FREEFINANCE_CLIENT_ID", "client")
Environment.SetEnvironmentVariable("FREEFINANCE_OAUTH_CLIENT_ID", "oauth-client")
Environment.SetEnvironmentVariable("FREEFINANCE_OAUTH_CLIENT_SECRET", "oauth-secret")

let invoices = ResizeArray<JObject>()
let requests = ResizeArray<string * string * string>()
let mutable customerExists = false
let mutable tokenRequests = 0
let mutable serverError : exn option = None
let server =
    task {
        while listener.IsListening do
            try
                let! context = listener.GetContextAsync()
                try
                    let request = context.Request
                    use reader = new System.IO.StreamReader(request.InputStream)
                    let! body = reader.ReadToEndAsync()
                    let path = request.Url.AbsolutePath.Replace("/api/2.0/clients/client", "")
                    requests.Add(request.HttpMethod, path, body)
                    if path <> "/api/2.0/auth/issuer" && path <> "/realm/protocol/openid-connect/token" then assertEqual "Bearer test-token" request.Headers.["Authorization"]
                    let json =
                        match request.HttpMethod, path with
                        | "GET", "/api/2.0/auth/issuer" -> $"{{\"url\":\"http://127.0.0.1:{port}/realm\",\"realm\":\"test\"}}"
                        | "POST", "/realm/protocol/openid-connect/token" ->
                            assertEqual "application/x-www-form-urlencoded" request.ContentType
                            assertEqual "grant_type=client_credentials&client_id=oauth-client&client_secret=oauth-secret" body
                            tokenRequests <- tokenRequests + 1
                            let lifetime = if tokenRequests = 1 then 1 else 3600
                            $"{{\"access_token\":\"test-token\",\"expires_in\":{lifetime}}}"
                        | "GET", "/mas/customers" -> if customerExists then "{\"content\":[{\"id\":\"customer-id\",\"customer_number\":\"OG-1\"}]}" else "{\"content\":[]}"
                        | "POST", "/mas/customers" -> customerExists <- true; "{\"id\":\"customer-id\",\"customer_number\":\"OG-1\",\"company_name\":\"Ortsgruppe\",\"street_name\":\"Hauptstrasse\",\"street_number\":\"5\",\"zip_code\":\"1010\",\"city\":\"Wien\",\"country\":{\"code\":\"AT\"}}"
                        | "GET", "/mas/customers/customer-id" -> "{\"id\":\"customer-id\",\"customer_number\":\"OG-1\",\"email_address\":\"old@example.org\",\"street_number\":\"77\",\"country\":{\"code\":\"AT\"},\"iban\":\"AT000000000000000000\",\"account_owner\":\"Existing holder\",\"default_account\":{\"id\":\"account-id\"}}"
                        | "PUT", "/mas/customers/customer-id" -> "{\"id\":\"customer-id\",\"customer_number\":\"OG-1\",\"company_name\":\"Updated Ortsgruppe\",\"street_name\":\"Neue Gasse\",\"street_number\":\"17\",\"zip_code\":\"1020\",\"city\":\"Wien\",\"country\":{\"code\":\"AT\"}}"
                        | "GET", "/inv/invoices" -> JObject(JProperty("content", JArray(invoices))).ToString()
                        | "GET", "/inv/payment_terms" -> "{\"content\":[{\"id\":\"term-later\",\"name\":\"Kopfquote\"},{\"id\":\"term-now\",\"name\":\"Sofort\"}]}"
                        | "GET", "/inv/document_sequence_groups" -> "{\"content\":[{\"id\":\"sequence-id\",\"name\":\"MB-Kopfquoten\"}]}"
                        | "GET", "/inv/layout_setups" -> "{\"content\":[{\"id\":\"layout-id\",\"description\":\"VorlageOhneUSt\"}]}"
                        | "GET", "/itm/items" ->
                            let number = request.QueryString.["search"]
                            JObject(JProperty("content", JArray(JObject(JProperty("id", "item-" + number), JProperty("number", number))))).ToString()
                        | "POST", "/inv/invoices" ->
                            let data = JObject.Parse body
                            let invoice = JObject(JProperty("id", "invoice-" + string invoices.Count), JProperty("note", data.["note"].DeepClone()), JProperty("state", "STAGING"), JProperty("due_date", data.["due_date"].DeepClone()), JProperty("total", 123.45m))
                            invoices.Add invoice
                            invoice.ToString()
                        | "POST", path when path.StartsWith("/inv/invoices/") && path.EndsWith("/finalize") ->
                            let invoiceId = path.Substring("/inv/invoices/".Length).Replace("/finalize", "")
                            let invoice = invoices |> Seq.find (fun value -> string value.["id"] = invoiceId)
                            invoice.["state"] <- JValue("FINALIZED")
                            invoice.ToString()
                        | _ -> failwithf "Unexpected request %s %s" request.HttpMethod path
                    let bytes = Encoding.UTF8.GetBytes json
                    context.Response.StatusCode <- 200
                    context.Response.ContentType <- "application/json"
                    do! context.Response.OutputStream.WriteAsync(bytes, 0, bytes.Length)
                    context.Response.Close()
                with error ->
                    serverError <- Some error
                    context.Response.StatusCode <- 500
                    context.Response.Close()
            with :? HttpListenerException -> ()
    }

let run work = work |> Async.AwaitTask |> Async.RunSynchronously
let checkServer () = serverError |> Option.iter raise

let createdCustomerId, _ = FreeFinance.upsertCustomer customer |> run
assertEqual "customer-id" createdCustomerId
let customerId, updatedCustomer = FreeFinance.upsertCustomer customer |> run
assertEqual "customer-id" customerId
checkServer ()
let update = requests |> Seq.find (fun (method', path, _) -> method' = "PUT" && path = "/mas/customers/customer-id") |> fun (_, _, body) -> JObject.Parse body
assertEqual "anna@example.org" (string update.["email_address"])
assertEqual "account-id" (string update.["default_account"])
assertEqual "010093403" (string update.["attribute1"])
assertEqual "Anna" (string update.["first_name"])
assertEqual "Beispiel" (string update.["last_name"])
assertEqual "anna@example.org" (string update.["email_address"])
assertEqual "RLNWATWWWRN" (string update.["bic"])
assertEqual "Hauptstrasse" (string update.["street_name"])
assertEqual "5" (string update.["street_number"])
assertEqual "AT" (string update.["country"])
assertEqual "AT000000000000000000" (string update.["iban"])
assertEqual "Existing holder" (string update.["account_owner"])

let command : InvoiceCommand =
    { year = 2027; final = false; customer = customer; customerUid = Some customerId; updatedCustomer = Some updatedCustomer; requestedAt = DateTime(2027, 12, 30, 12, 0, 0, DateTimeKind.Utc) }
let envelope = { meta = { messageId = "id"; correlationId = "correlation"; causationId = None; createdAt = command.requestedAt; schemaVersion = 1 }; message = CreateInvoiceCommand command }
assertEqual (Ok envelope) (envelope |> Envelope.encodeToString |> Envelope.decodeFromString)
let draft = FreeFinance.createInvoice "first" command |> run
assertEqual 123.45m draft.amount
let repeated = FreeFinance.createInvoice "first" command |> run
assertEqual draft.invoiceUid repeated.invoiceUid
assertEqual 1 invoices.Count
let firstBody = requests |> Seq.find (fun (method', path, _) -> method' = "POST" && path = "/inv/invoices") |> fun (_, _, body) -> JObject.Parse body
assertEqual "2027-12-31" (string firstBody.["due_date"])
assertEqual "term-later" (string firstBody.["payment_term"])
assertEqual true (firstBody.["manual_address"].Value<bool>())
assertEqual "Updated Ortsgruppe" (string firstBody.["address"].["company_name"])
assertEqual "Neue Gasse" (string firstBody.["address"].["street_name"])
assertEqual "17" (string firstBody.["address"].["street_number"])
assertEqual "1020" (string firstBody.["address"].["zip_code"])
assertEqual "AT" (string firstBody.["address"].["country"])
assertEqual "Aufgrund Ihrer Ortsgruppenmeldung schreiben wir für das Jahr 2027 folgende Kopfquoten vor:" (string firstBody.["text_top"])
let lines = firstBody.["lines"] :?> JArray
let quantities = lines |> Seq.map (fun line -> string line.["item"], int line.["amount"]) |> Map.ofSeq
assertEqual (Map.ofList [ "item-2027-990", 3; "item-2027-991", 2; "item-2027-992", 1; "item-2027-994", 5; "item-2027-995", 9 ]) quantities

let invoiceCountBeforeExemption = invoices.Count
let requestCountBeforeExemption = requests.Count
let exemptCommand = { command with customer = { customer with befreitBis = Some 2027 }; customerUid = None; updatedCustomer = None }
let exemptResult = FreeFinance.createInvoice "exempt" exemptCommand |> run
assertEqual true exemptResult.success
assertEqual 0M exemptResult.amount
assertEqual "" exemptResult.invoiceUid
assertEqual invoiceCountBeforeExemption invoices.Count
assertEqual requestCountBeforeExemption requests.Count
let exemptEnvelope : Envelope = { meta = { messageId = "exempt-result"; correlationId = "exempt"; causationId = None; createdAt = DateTime.UtcNow; schemaVersion = 1 }; message = InvoicePostedEvent exemptResult }
let encodedExempt = exemptEnvelope |> Envelope.encodeToString
assertEqual true (encodedExempt.Contains("\"zvr\""))
assertEqual false (encodedExempt.Contains("\"og\""))
assertEqual (Ok exemptEnvelope) (encodedExempt |> Envelope.decodeFromString)
let callbackPayload = InvoicePostedEvent.callbackEncoder { exemptResult with amount = 123.45M } |> Encode.toString 0 |> JObject.Parse
assertEqual exemptResult.zvr (string callbackPayload.["zvr"])
assertEqual JTokenType.Float callbackPayload.["amount"].Type
assertEqual 123.45M (callbackPayload.["amount"].Value<decimal>())

let resultPostedEvent : InvoiceResultPostedEvent = { messageId = "test-id"; httpStatusCode = 200; httpReasonPhrase = "OK"; jsonResponse = """{"status":"received"}""" }
let resultEnvelope : Envelope = { meta = { messageId = "result-id"; correlationId = "result-correlation"; causationId = Some "exempt-result"; createdAt = DateTime.UtcNow; schemaVersion = 1 }; message = InvoiceResultPostedEvent resultPostedEvent }
let encodedResult = resultEnvelope |> Envelope.encodeToString
assertEqual true (encodedResult.Contains("\"httpStatusCode\""))
assertEqual true (encodedResult.Contains("\"jsonResponse\""))
assertEqual 200 resultPostedEvent.httpStatusCode
assertEqual "OK" resultPostedEvent.httpReasonPhrase
assertEqual (Ok resultEnvelope) (encodedResult |> Envelope.decodeFromString)

let expiredExemption = { command with customer = { customer with befreitBis = Some 2026 } }
FreeFinance.createInvoice "expired-exemption" expiredExemption |> run |> ignore
assertEqual (invoiceCountBeforeExemption + 1) invoices.Count

let finalCommand = { command with final = true; requestedAt = DateTime(2027, 12, 31, 12, 0, 0, DateTimeKind.Utc) }
let final = FreeFinance.createInvoice "second" finalCommand |> run
assertEqual true final.final
let finalizedInvoice = invoices |> Seq.find (fun invoice -> string invoice.["id"] = final.invoiceUid)
assertEqual "FINALIZED" (string finalizedInvoice.["state"])
let secondBody = requests |> Seq.filter (fun (method', path, _) -> method' = "POST" && path = "/inv/invoices") |> Seq.last |> fun (_, _, body) -> JObject.Parse body
assertEqual "2027-12-31" (string secondBody.["due_date"])
assertEqual "term-now" (string secondBody.["payment_term"])

let fullCustomer = { customer with o = 15; ao = 0; a = 0; e = 0 }
let afterDeadline = { command with customer = fullCustomer; requestedAt = DateTime(2028, 1, 2, 12, 0, 0, DateTimeKind.Utc) }
FreeFinance.createInvoice "third" afterDeadline |> run |> ignore
let thirdBody = requests |> Seq.filter (fun (method', path, _) -> method' = "POST" && path = "/inv/invoices") |> Seq.last |> fun (_, _, body) -> JObject.Parse body
assertEqual "2028-01-02" (string thirdBody.["due_date"])
assertEqual false (thirdBody.["lines"] |> Seq.exists (fun line -> string line.["item"] = "item-2027-995"))

let tokenCustomerId, _ = FreeFinance.upsertCustomer customer |> run
assertEqual "customer-id" tokenCustomerId
let tokenCustomerIdAgain, _ = FreeFinance.upsertCustomer customer |> run
assertEqual "customer-id" tokenCustomerIdAgain
assertEqual 2 (requests |> Seq.filter (fun (method', path, _) -> method' = "GET" && path = "/api/2.0/auth/issuer") |> Seq.length)
assertEqual 2 (requests |> Seq.filter (fun (method', path, _) -> method' = "POST" && path = "/realm/protocol/openid-connect/token") |> Seq.length)
checkServer ()
listener.Stop()
printfn "Invoice workflow mock tests passed"