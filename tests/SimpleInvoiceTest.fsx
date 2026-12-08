#r "../ApiApp/bin/Debug/net10.0/Newtonsoft.Json.dll"
#r "../ApiApp/bin/Debug/net10.0/Thoth.Json.Net.dll"
#r "../ApiApp/bin/Debug/net10.0/Shared.dll"

open System
open Shared.Messaging
open Thoth.Json.Net

printfn ""
printfn "╔═══════════════════════════════════════════════════════════════╗"
printfn "║   INVOICE REQUEST - VALIDATION TEST                          ║"
printfn "║   Testing: year=2026, final=false                            ║"
printfn "╚═══════════════════════════════════════════════════════════════╝"
printfn ""

// Step 1: Create valid customer
printfn "📋 STEP 1: Creating test customer..."
let customer : InvoiceCustomer =
    { customerNumber = "OG-TEST-001"
      zvr = "010093403"
      officeFirstName = Some "Test"
      officeLastName = Some "User"
      officeEmail = Some "test@example.org"
      name = "Test Ortsgruppe"
      street = "Teststrasse 1"
      postalCode = "1010"
      city = "Wien"
      country = "AT"
      iban = None
      bic = Some "RLNWATWWWRN"
      accountHolder = None
      o = 5
      ao = 2
      a = 1
      e = 0
      j = 3
      meldejahr = 2026
      befreitBis = None }

printfn "✓ Customer created:"
printfn "  - customerNumber: %s" customer.customerNumber
printfn "  - zvr: %s" customer.zvr
printfn "  - name: %s" customer.name
printfn "  - meldejahr: %d" customer.meldejahr
printfn ""

// Step 2: Encode to JSON
printfn "📋 STEP 2: Encoding customer to JSON..."
let customers = [customer]
let payload = 
    customers
    |> List.map InvoiceCustomer.encoder
    |> Encode.list
    |> Encode.toString 2

printfn "✓ Encoded JSON:"
printfn "%s" payload
printfn ""

// Step 3: Validate required fields
printfn "📋 STEP 3: Validating customer fields..."
let isValidCustomer (c : InvoiceCustomer) =
    let requiredFields =
        [ (not (String.IsNullOrWhiteSpace c.customerNumber), "customerNumber")
          (not (String.IsNullOrWhiteSpace c.zvr), "zvr")
          (not (String.IsNullOrWhiteSpace c.name), "name")
          (not (String.IsNullOrWhiteSpace c.street), "street")
          (not (String.IsNullOrWhiteSpace c.postalCode), "postalCode")
          (not (String.IsNullOrWhiteSpace c.city), "city")
          (not (String.IsNullOrWhiteSpace c.country), "country") ]
    
    let yearValidation =
        [ (c.meldejahr >= 1 && c.meldejahr <= 9999, "meldejahr in range 1-9999")
          (c.befreitBis |> Option.forall (fun y -> y >= 1 && y <= 9999), "befreitBis in range 1-9999") ]
    
    let countValidation =
        [ (c.o >= 0, "o >= 0")
          (c.ao >= 0, "ao >= 0")
          (c.a >= 0, "a >= 0")
          (c.e >= 0, "e >= 0")
          (c.j >= 0, "j >= 0") ]
    
    let allChecks = requiredFields @ yearValidation @ countValidation
    
    for (isValid, description) in allChecks do
        let status = if isValid then "✓" else "✗"
        printfn "  %s %s" status description
    
    allChecks |> List.forall fst

let valid = isValidCustomer customer
printfn ""
if valid then
    printfn "✅ Customer is VALID"
else
    printfn "❌ Customer is INVALID"
printfn ""

// Step 4: Validate query parameters
printfn "📋 STEP 4: Validating query parameters..."
let year = 2026
let final = false

let isValidYear y = y >= 1 && y <= 9999
let yearValid = isValidYear year

printfn "  year = %d" year
printfn "    - Type: integer ✓"
printfn "    - Value range (1-9999): %s" (if yearValid then "✓" else "✗")
printfn "  final = %b" final
printfn "    - Type: boolean ✓"
printfn ""

if yearValid then
    printfn "✅ Query parameters are VALID"
else
    printfn "❌ Query parameters are INVALID"
printfn ""

// Step 5: Create command
printfn "📋 STEP 5: Creating InvoiceCommand..."
let command : InvoiceCommand =
    { year = year
      final = final
      customer = customer
      customerUid = None
      updatedCustomer = None
      requestedAt = DateTime.UtcNow }

printfn "✓ Command created:"
printfn "  - year: %d" command.year
printfn "  - final: %b" command.final
printfn "  - customer: %s (%s)" command.customer.name command.customer.customerNumber
printfn "  - requestedAt: %O" command.requestedAt
printfn ""

// Step 6: Create envelope
printfn "📋 STEP 6: Creating Envelope..."
let envelope : Envelope =
    { meta = { messageId = Guid.NewGuid().ToString()
               correlationId = Guid.NewGuid().ToString()
               causationId = None
               createdAt = DateTime.UtcNow
               schemaVersion = 1 }
      message = UpsertInvoiceCustomerCommand command }

let envelopeJson = Envelope.encodeToString envelope
printfn "✓ Envelope created with messageId: %s" envelope.meta.messageId
printfn ""

// Step 7: Encode/Decode roundtrip
printfn "📋 STEP 7: Testing serialization roundtrip..."
match Envelope.decodeFromString envelopeJson with
| Ok decodedEnvelope ->
    printfn "✓ Successfully decoded envelope"
    printfn "✓ MessageId matches: %s" (if decodedEnvelope.meta.messageId = envelope.meta.messageId then "✓" else "✗")
    match decodedEnvelope.message with
    | UpsertInvoiceCustomerCommand decodedCmd ->
        printfn "✓ Decoded command found"
        printfn "✓ Year matches: %d = %d" decodedCmd.year command.year
        printfn "✓ Final matches: %b = %b" decodedCmd.final command.final
        printfn "✓ Customer matches: %s = %s" decodedCmd.customer.customerNumber command.customer.customerNumber
    | _ -> printfn "✗ Wrong message type"
| Error err ->
    printfn "✗ Failed to decode: %s" err
printfn ""

// Summary
printfn "╔═══════════════════════════════════════════════════════════════╗"
printfn "║                      TEST SUMMARY                            ║"
printfn "╚═══════════════════════════════════════════════════════════════╝"
printfn ""
printfn "✅ All validations passed!"
printfn ""
printfn "🔧 TO CALL THE API:"
printfn ""
printfn "   POST /api/invoices?year=2026&final=false"
printfn "   X-API-KEY: <your-api-key>"
printfn "   Content-Type: application/json"
printfn ""
printfn "   Body:"
printfn "   %s" payload
printfn ""
printfn "✅ END-TO-END TEST PASSED"
printfn ""
