#r "../WorkerApp/bin/Debug/net10.0/Newtonsoft.Json.dll"
#r "../WorkerApp/bin/Debug/net10.0/Thoth.Json.Net.dll"
#r "../WorkerApp/bin/Debug/net10.0/Shared.dll"

open System
open Shared.Messaging
open Thoth.Json.Net
open Newtonsoft.Json.Linq

let assertEqual expected actual =
    if expected <> actual then failwithf "Expected %A, got %A" expected actual

printfn "Testing InvoiceResultPostedEvent Serialization..."

let callbackResponse : InvoiceResultPostedEvent = {
    messageId = "invoice-123:result"
    httpStatusCode = 200
    httpReasonPhrase = "OK"
    jsonResponse = """{"status":"received","timestamp":"2026-12-08T07:05:00Z","invoiceId":"inv-456"}"""
}

// Create envelope with callback response
let envelope : Envelope = {
    meta = {
        messageId = "result-id-001"
        correlationId = "invoice-123"
        causationId = Some "invoice-123:result"
        createdAt = DateTime(2026, 12, 8, 7, 5, 48, DateTimeKind.Utc)
        schemaVersion = 1
    }
    message = InvoiceResultPostedEvent callbackResponse
}

// Encode to string
let encodedString = Envelope.encodeToString envelope
printfn "Encoded Envelope:\n%s\n" encodedString

// Parse as JSON to verify structure
let json = JObject.Parse encodedString
assertEqual "InvoiceResultPostedEvent" (string json.["meta"].["messageType"])
assertEqual 200 (json.["payload"].["httpStatusCode"].Value<int>())
assertEqual "OK" (string json.["payload"].["httpReasonPhrase"])
assertEqual """{"status":"received","timestamp":"2026-12-08T07:05:00Z","invoiceId":"inv-456"}""" (string json.["payload"].["jsonResponse"])

// Decode back
match Envelope.decodeFromString encodedString with
| Ok decodedEnvelope ->
    assertEqual envelope.meta.messageId decodedEnvelope.meta.messageId
    assertEqual envelope.meta.correlationId decodedEnvelope.meta.correlationId
    (match decodedEnvelope.message with
     | InvoiceResultPostedEvent decoded ->
         assertEqual callbackResponse.messageId decoded.messageId
         assertEqual callbackResponse.httpStatusCode decoded.httpStatusCode
         assertEqual callbackResponse.httpReasonPhrase decoded.httpReasonPhrase
         assertEqual callbackResponse.jsonResponse decoded.jsonResponse
     | _ -> failwith "Expected InvoiceResultPostedEvent")
    printfn "✓ Callback response serialization and deserialization successful"
| Error error ->
    failwithf "Failed to decode: %s" error

// Test with error response
printfn "\nTesting error response scenario..."
let errorResponse : InvoiceResultPostedEvent = {
    messageId = "invoice-456:result"
    httpStatusCode = 400
    httpReasonPhrase = "Bad Request"
    jsonResponse = """{"error":"Invalid payload","code":"INVALID_DATA"}"""
}

let errorEnvelope : Envelope = {
    meta = {
        messageId = "result-id-002"
        correlationId = "invoice-456"
        causationId = Some "invoice-456:result"
        createdAt = DateTime.UtcNow
        schemaVersion = 1
    }
    message = InvoiceResultPostedEvent errorResponse
}

let encodedErrorString = Envelope.encodeToString errorEnvelope
let errorJson = JObject.Parse encodedErrorString
assertEqual 400 (errorJson.["payload"].["httpStatusCode"].Value<int>())
printfn "✓ Error response handling successful"

printfn "\nAll callback response tests passed!"
