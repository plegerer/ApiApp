module FreeFinance

open System
open System.Collections.Generic
open System.Net.Http
open System.Net.Http.Headers
open System.Text
open System.Text.RegularExpressions
open System.Threading
open System.Threading.Tasks
open Newtonsoft.Json.Linq
open Thoth.Json.Net
open Shared.Messaging

let private http = new HttpClient()

let private requiredEnvironment name =
    match Environment.GetEnvironmentVariable name with
    | value when not (String.IsNullOrWhiteSpace value) -> value
    | _ -> failwithf "Missing environment variable %s" name

let private baseUrl () =
    let root = (requiredEnvironment "FREEFINANCE_BASE_URL").TrimEnd('/')
    let client = Uri.EscapeDataString(requiredEnvironment "FREEFINANCE_CLIENT_ID")
    $"{root}/clients/{client}"

let private tokenLock = new SemaphoreSlim(1, 1)
let mutable private cachedToken : (string * DateTime) option = None

let private accessToken () =
    task {
        do! tokenLock.WaitAsync()
        try
            match cachedToken with
            | Some (token, expiresAt) when expiresAt > DateTime.UtcNow -> return token
            | _ ->
                let clientId = requiredEnvironment "FREEFINANCE_OAUTH_CLIENT_ID"
                let clientSecret = requiredEnvironment "FREEFINANCE_OAUTH_CLIENT_SECRET"
                let root = (requiredEnvironment "FREEFINANCE_BASE_URL").TrimEnd('/')
                use! issuerResponse = http.GetAsync(root + "/auth/issuer")
                if not issuerResponse.IsSuccessStatusCode then failwithf "FreeFinance issuer endpoint returned HTTP %d" (int issuerResponse.StatusCode)
                let! issuerJson = issuerResponse.Content.ReadAsStringAsync()
                let issuer =
                    match Decode.fromString (Decode.field "url" Decode.string) issuerJson with
                    | Ok value -> value
                    | Error _ -> failwith "Invalid FreeFinance issuer response"
                let issuerUri =
                    match Uri.TryCreate(issuer, UriKind.Absolute) with
                    | true, uri when uri.Scheme = Uri.UriSchemeHttps || (uri.Scheme = Uri.UriSchemeHttp && uri.IsLoopback) -> uri
                    | _ -> failwith "FreeFinance issuer URL must use HTTPS"
                let tokenUrl = issuerUri.AbsoluteUri.TrimEnd('/') + "/protocol/openid-connect/token"
                use body = new FormUrlEncodedContent([ KeyValuePair("grant_type", "client_credentials"); KeyValuePair("client_id", clientId); KeyValuePair("client_secret", clientSecret) ])
                use! response = http.PostAsync(tokenUrl, body)
                let! json = response.Content.ReadAsStringAsync()
                if not response.IsSuccessStatusCode then failwithf "FreeFinance token endpoint returned HTTP %d" (int response.StatusCode)
                let decoder = Decode.object (fun get -> get.Required.Field "access_token" Decode.string, get.Required.Field "expires_in" Decode.int)
                match Decode.fromString decoder json with
                | Error _ -> return failwith "Invalid token response"
                | Ok (token, lifetime) ->
                    cachedToken <- Some (token, DateTime.UtcNow.AddSeconds(float (max 0 (lifetime - 60))))
                    return token
        finally
            tokenLock.Release() |> ignore
    }

let private request method' path (body : string option) =
    task {
        use request = new HttpRequestMessage(method', baseUrl () + path)
        let! token = accessToken ()
        request.Headers.Authorization <- AuthenticationHeaderValue("Bearer", token)
        match body with
        | Some json -> request.Content <- new StringContent(json, Encoding.UTF8, "application/json")
        | None -> ()
        let! response = http.SendAsync(request)
        use response = response
        let! content = response.Content.ReadAsStringAsync()
        if not response.IsSuccessStatusCode then
            failwithf "FreeFinance %s %s returned HTTP %d" (method'.ToString()) path (int response.StatusCode)
        match Decode.fromString Decode.value content with
        | Ok value -> return value
        | Error error -> return failwithf "Invalid FreeFinance response: %s" error
    }

let private read decoder value =
    match Decode.fromValue "$" decoder value with
    | Ok result -> result
    | Error error -> failwithf "Invalid FreeFinance response: %s" error

let private field name decoder value = read (Decode.field name decoder) value
let private optionalField name decoder value = read (Decode.object (fun get -> get.Optional.Field name decoder)) value

let private getAll (path : string) =
    let rec loop offset accumulated =
        task {
            let separator = if path.Contains "?" then "&" else "?"
            let! value = request HttpMethod.Get $"{path}{separator}limit=100&offset={offset}" None
            let content = field "content" (Decode.list Decode.value) value
            let all = accumulated @ content
            let total = optionalField "total_count" Decode.int value
            if content.Length = 0 || (match total with Some count -> all.Length >= count | None -> content.Length < 100) then
                return all
            else
                return! loop (offset + content.Length) all
        }
    loop 0 []

let private unique description values =
    match values with
    | [ value ] -> value
    | [] -> failwithf "%s not found" description
    | _ -> failwithf "%s is not unique" description

let private id value = field "id" Decode.string value

let private findBy fieldName name path =
    task {
        let! values = getAll path
        return values |> List.filter (fun value -> optionalField fieldName Decode.string value = Some name) |> unique name |> id
    }

let private customerFields =
    [ "account_number"; "account_owner"; "address_branch_no"; "attribute1"; "attribute2"; "attribute3"; "attribute4"; "attribute5";
      "bank_branch_number"; "bank_name"; "bcc_email_address"; "bic"; "cc_email_address"; "city"; "comp_salutation_code";
      "company_name"; "contra_account"; "country"; "customer_number"; "default_account"; "default_delivery_address";
      "default_dunning_level"; "default_invoice_address"; "default_payment_term"; "default_taxes"; "description"; "discount";
      "dunning_stop"; "dunning_stop_reason"; "duns"; "email_address"; "fax_number"; "first_name"; "gln"; "has_valid_tax_number";
      "iban"; "ignore_in_bsa"; "last_name"; "messenger"; "mobile_number"; "my_supplier_number"; "no_vat_number"; "other_identifier";
      "rating"; "region"; "salutation_code"; "shortcut"; "street_name"; "street_number"; "tags"; "tax_number";
      "tax_number_validation_date"; "tax_number_validation_type"; "tel_number"; "title"; "visible"; "web_address"; "zip_code" ]

let private countryCode (country : string) =
    match country.Trim().ToLowerInvariant() with
    | "österreich" | "osterreich" | "austria" | "at" -> "AT"
    | value when Regex.IsMatch(value, "^[a-z]{2}$") -> value.ToUpperInvariant()
    | _ -> failwithf "Country must be a two-letter ISO country code or a supported country name: %s" country

let private splitStreet (street : string) =
    let matched = Regex.Match(street.Trim(), "^(.+?)\\s+(\\d+[a-zA-Z]?(?:[-/]\\w+)?)$")
    if matched.Success then matched.Groups.[1].Value, matched.Groups.[2].Value
    else street.Trim(), ""

let private customerBody (existing : JToken option) (customer : InvoiceCustomer) =
    let result = JObject()
    match existing with
    | Some value ->
        for name in customerFields do
            let value = value.[name]
            if not (isNull value) && value.Type <> JTokenType.Null then
                if name = "default_taxes" then
                    let taxes = JObject()
                    for tax in value.Children<JProperty>() do
                        let entry = tax.Value.["tax_class_entry"]
                        if not (isNull entry) && not (isNull entry.["id"]) then
                            taxes.[tax.Name] <- JObject(JProperty("tax_class_entry", entry.["id"].DeepClone()))
                    result.[name] <- taxes
                elif value.Type = JTokenType.Object then
                    let key = if name = "country" || name = "region" then "code" else "id"
                    if isNull value.[key] then failwithf "Cannot preserve customer field %s" name
                    result.[name] <- value.[key].DeepClone()
                else result.[name] <- value.DeepClone()
    | None -> ()
    let streetName, streetNumber = splitStreet customer.street
    let changes =
        Encode.object [ "customer_number", Encode.string customer.customerNumber; "company_name", Encode.string customer.name;
                        "street_name", Encode.string streetName; "street_number", Encode.string streetNumber; "zip_code", Encode.string customer.postalCode;
                        "city", Encode.string customer.city; "country", Encode.string (countryCode customer.country) ]
    for property in (changes :?> JObject).Properties() do
        result.[property.Name] <- property.Value.DeepClone()
    result.["attribute1"] <- JValue(customer.zvr)
    customer.officeFirstName |> Option.iter (fun value -> result.["first_name"] <- JValue(value))
    customer.officeLastName |> Option.iter (fun value -> result.["last_name"] <- JValue(value))
    customer.officeEmail |> Option.iter (fun value -> result.["email_address"] <- JValue(value))
    customer.iban |> Option.iter (fun value -> result.["iban"] <- JValue(value))
    customer.bic |> Option.iter (fun value -> result.["bic"] <- JValue(value))
    customer.accountHolder |> Option.iter (fun value -> result.["account_owner"] <- JValue(value))
    result.ToString(Newtonsoft.Json.Formatting.None)

let upsertCustomer (customer : InvoiceCustomer) =
    task {
        let number = Uri.EscapeDataString customer.customerNumber
        let! customers = getAll $"/mas/customers?customer_number={number}"
        let matches = customers |> List.filter (fun value -> optionalField "customer_number" Decode.string value = Some customer.customerNumber)
        match matches with
        | [] ->
            let! created = request HttpMethod.Post "/mas/customers" (Some (customerBody None customer))
            if optionalField "customer_number" Decode.string created <> Some customer.customerNumber then
                failwith "FreeFinance did not preserve the requested customer number"
            return id created, Encode.toString 0 created
        | [ customerRecord ] ->
            let customerId = id customerRecord
            let! current = request HttpMethod.Get $"/mas/customers/{Uri.EscapeDataString customerId}" None
            let! updated = request HttpMethod.Put $"/mas/customers/{Uri.EscapeDataString customerId}" (Some (customerBody (Some current) customer))
            return id updated, Encode.toString 0 updated
        | _ -> return failwithf "Multiple customers have customer number %s" customer.customerNumber
    }

let private invoiceLine number quantity =
    Encode.object [ "item", Encode.string number; "amount", Encode.int quantity; "item_defaulting", Encode.bool true ]

let private responseString (customer : JObject) name fallback =
    match customer.[name] with
    | :? JValue as value when value.Type = JTokenType.String && not (String.IsNullOrWhiteSpace(string value)) -> string value
    | _ -> fallback

let private invoiceAddress (updatedCustomer : JObject) (input : InvoiceCustomer) =
    let fallbackStreet, fallbackNumber = splitStreet input.street
    let fallbackCountry = countryCode input.country
    let country =
        match updatedCustomer.["country"] with
        | :? JObject as value -> responseString value "code" fallbackCountry
        | _ -> responseString updatedCustomer "country" fallbackCountry
    Encode.object
        [ "company_name", Encode.string (responseString updatedCustomer "company_name" input.name)
          "street_name", Encode.string (responseString updatedCustomer "street_name" fallbackStreet)
          "street_number", Encode.string (responseString updatedCustomer "street_number" fallbackNumber)
          "zip_code", Encode.string (responseString updatedCustomer "zip_code" input.postalCode)
          "city", Encode.string (responseString updatedCustomer "city" input.city)
          "country", Encode.string country ]

let private createInvoiceForNonExempt correlationId (command : InvoiceCommand) =
    task {
        let customerId = command.customerUid |> Option.defaultWith (fun () -> failwith "Missing FreeFinance customer id")
        let updatedCustomer = command.updatedCustomer |> Option.map JObject.Parse |> Option.defaultWith (fun () -> failwith "Missing updated FreeFinance customer object")
        if string updatedCustomer.["id"] <> customerId then
            failwith "Updated FreeFinance customer id does not match the invoice customer id"
        let marker = "ApiApp:" + correlationId
        let! existing = getAll $"/inv/invoices?customer={Uri.EscapeDataString customerId}"
        let matching = existing |> List.filter (fun value -> optionalField "note" Decode.string value = Some marker)
        let today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(command.requestedAt, TimeZoneInfo.FindSystemTimeZoneById("Europe/Vienna")))
        let deadline = DateOnly(command.year, 12, 31)
        let dueDate = if today < deadline then deadline else today
        let paymentName = if today < deadline then "Kopfquote" else "Sofort"
        let! payment = findBy "name" paymentName "/inv/payment_terms"
        let! sequence = findBy "name" "MB-Kopfquoten" "/inv/document_sequence_groups"
        let! layout = findBy "description" "VorlageOhneUSt" "/inv/layout_setups"
        let! invoice =
            task {
                match matching with
                | [ invoice ] -> return invoice
                | _ :: _ -> return failwith "Multiple invoices match the same operation"
                | [] ->
                    let counts = [ 990, command.customer.o; 991, command.customer.ao; 992, command.customer.a; 993, command.customer.e; 994, command.customer.j ]
                    let totalHeads = int64 command.customer.o + int64 command.customer.ao + int64 command.customer.a + int64 command.customer.e
                    let counts = counts @ [ 995, int (max 0L (15L - totalHeads)) ]
                    let! lines =
                        counts |> List.filter (fun (_, quantity) -> quantity > 0) |> List.map (fun (suffix, quantity) ->
                            task {
                                let number = $"{command.year}-{suffix}"
                                let! item = findBy "number" number $"/itm/items?search={Uri.EscapeDataString number}"
                                return invoiceLine item quantity
                            }) |> Task.WhenAll
                    let body =
                        Encode.object [ "customer", Encode.string customerId; "manual_address", Encode.bool true;
                                        "address", invoiceAddress updatedCustomer command.customer;
                                        "date", Encode.string (today.ToString("yyyy-MM-dd"));
                                        "due_date", Encode.string (dueDate.ToString("yyyy-MM-dd")); "payment_term", Encode.string payment;
                                        "sequence_group", Encode.string sequence; "layout_setup", Encode.string layout;
                                        "text_top", Encode.string $"Aufgrund Ihrer Ortsgruppenmeldung schreiben wir für das Jahr {command.year} folgende Kopfquoten vor:";
                                        "note", Encode.string marker; "finalize", Encode.bool false; "lines", Encode.list (Array.toList lines) ]
                        |> Encode.toString 0
                    return! request HttpMethod.Post "/inv/invoices" (Some body)
            }
        let invoiceId = id invoice
        let expectedDueDate = dueDate.ToString("yyyy-MM-dd")
        if optionalField "due_date" Decode.string invoice <> Some expectedDueDate then
            failwith "FreeFinance returned a different due date; check the payment term configuration"
        let state = field "state" Decode.string invoice
        if state <> "STAGING" && state <> "FINALIZED" then
            failwithf "FreeFinance invoice has unexpected state %s" state
        if not command.final && state <> "STAGING" then
            failwith "The invoice is already finalized but a draft was requested"
        let! result =
            if command.final && state <> "FINALIZED" then
                let body = Encode.object [ "payment_term", Encode.string payment; "sequence_group", Encode.string sequence; "layout_setup", Encode.string layout ] |> Encode.toString 0
                request HttpMethod.Post $"/inv/invoices/{Uri.EscapeDataString invoiceId}/finalize" (Some body)
            else Task.FromResult invoice
        if optionalField "due_date" Decode.string result <> Some expectedDueDate then
            failwith "FreeFinance returned a different due date; check the payment term configuration"
        if command.final && field "state" Decode.string result <> "FINALIZED" then
            failwith "FreeFinance did not finalize the invoice"
        return { zvr = command.customer.zvr; year = command.year; amount = field "total" Decode.decimal result; success = true; invoiceUid = invoiceId; final = command.final }
    }

let createInvoice correlationId (command : InvoiceCommand) =
    match command.customer.befreitBis with
    | Some exemptUntil when exemptUntil >= command.customer.meldejahr ->
        Task.FromResult
            { zvr = command.customer.zvr
              year = command.year
              amount = 0M
              success = true
              invoiceUid = ""
              final = false }
    | _ -> createInvoiceForNonExempt correlationId command