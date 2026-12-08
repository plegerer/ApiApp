namespace ServiceBusInvoiceWorker

open System
open System.IO
open System.Net.Http
open System.Text
open System.Threading
open System.Threading.Tasks
open Azure.Messaging.ServiceBus
open Azure.Storage.Blobs
open Microsoft.Extensions.Hosting
open Microsoft.Extensions.Logging
open Shared.Messaging
open Shared.Topology
open Thoth.Json.Net

type Worker(logger : ILogger<Worker>, bus : ServiceBusClient, blobs : BlobServiceClient) =
    inherit BackgroundService()

    let topology = Topology.loadTopology (Path.Combine(AppContext.BaseDirectory, "topology.json"))
    let http = new HttpClient()
    let callbackMinInterval = TimeSpan.FromSeconds 1.0
    // The callback processor handles one message at a time, so a plain timestamp is enough to space out POSTs, including redeliveries.
    let mutable lastCallbackAt = DateTime.MinValue
    let queue name = Topology.getIncomingQueue name topology |> Option.defaultWith (fun () -> failwithf "Missing incoming queue for %s" name)
    let outgoing name = Topology.getOutgoingQueue name topology |> Option.defaultWith (fun () -> failwithf "Missing outgoing queue for %s" name)
    let archive name = Topology.getArchiveContainer name topology |> Option.defaultWith (fun () -> failwithf "Missing archive for %s" name) |> blobs.GetBlobContainerClient
    let options () = ServiceBusProcessorOptions(MaxConcurrentCalls = 1, PrefetchCount = 0, AutoCompleteMessages = false, MaxAutoLockRenewalDuration = TimeSpan.FromMinutes 10.0)
    let customerProcessor = bus.CreateProcessor(queue "UpsertInvoiceCustomerCommand", options ())
    let invoiceProcessor = bus.CreateProcessor(queue "CreateInvoiceCommand", options ())
    let callbackProcessor = bus.CreateProcessor(queue "InvoicePostedEvent", options ())
    let customerSender = bus.CreateSender(outgoing "UpsertInvoiceCustomerCommand")
    let invoiceSender = bus.CreateSender(outgoing "CreateInvoiceCommand")
    let customerArchive = archive "UpsertInvoiceCustomerCommand"
    let invoiceArchive = archive "CreateInvoiceCommand"
    let callbackArchive = archive "InvoicePostedEvent"

    let decode (args : ProcessMessageEventArgs) =
        match Envelope.decodeFromString (args.Message.Body.ToString()) with
        | Ok envelope -> envelope
        | Error error -> failwithf "Invalid message envelope: %s" error

    let nextEnvelope suffix (input : Envelope) message =
        { meta = { messageId = input.meta.messageId + suffix; correlationId = input.meta.correlationId;
                   causationId = Some input.meta.messageId; createdAt = DateTime.UtcNow; schemaVersion = 1 }
          message = message }

    let save (container : BlobContainerClient) (envelope : Envelope) =
        task {
            let content = Envelope.encodeToString envelope
            use stream = new MemoryStream(Encoding.UTF8.GetBytes content)
            let! _ = container.GetBlobClient(envelope.meta.messageId + ".json").UploadAsync(stream, overwrite = true)
            return content
        }

    let publish container (sender : ServiceBusSender) envelope =
        task {
            let! content = save container envelope
            let message = ServiceBusMessage(content, MessageId = envelope.meta.messageId, CorrelationId = envelope.meta.correlationId)
            do! sender.SendMessageAsync message
        }

    let postResult (envelope : Envelope) (result : InvoicePostedEvent) =
        task {
            let url = Environment.GetEnvironmentVariable "INVOICE_RESULT_URL"
            if String.IsNullOrWhiteSpace url then failwith "Missing INVOICE_RESULT_URL"
            let payload = InvoicePostedEvent.callbackEncoder result |> Encode.toString 0
            use request = new HttpRequestMessage(HttpMethod.Post, url)
            request.Content <- new StringContent(payload, Encoding.UTF8, "application/json")
            request.Headers.Add("Idempotency-Key", envelope.meta.messageId)
            let key = Environment.GetEnvironmentVariable "INVOICE_RESULT_KEY"
            if String.IsNullOrWhiteSpace key then failwith "Missing INVOICE_RESULT_KEY"
            request.Headers.Add("X-API-KEY", key)
            let wait = lastCallbackAt + callbackMinInterval - DateTime.UtcNow
            if wait > TimeSpan.Zero then do! Task.Delay wait
            lastCallbackAt <- DateTime.UtcNow
            let! response = http.SendAsync request
            use response = response
            let! responseBody = response.Content.ReadAsStringAsync()
            return { messageId = envelope.meta.messageId; httpStatusCode = int response.StatusCode; httpReasonPhrase = response.ReasonPhrase; jsonResponse = responseBody }
        }

    let processCustomer envelope =
        task {
            match envelope.message with
            | UpsertInvoiceCustomerCommand command ->
                let! customerId, updatedCustomer = FreeFinance.upsertCustomer command.customer
                let next = nextEnvelope ":invoice" envelope (CreateInvoiceCommand { command with customerUid = Some customerId; updatedCustomer = Some updatedCustomer })
                do! publish customerArchive customerSender next
            | _ -> failwith "Expected UpsertInvoiceCustomerCommand"
        }

    let processInvoice envelope =
        task {
            match envelope.message with
            | CreateInvoiceCommand command ->
                let! result = FreeFinance.createInvoice envelope.meta.correlationId command
                let next = nextEnvelope ":result" envelope (InvoicePostedEvent result)
                do! publish invoiceArchive invoiceSender next
            | _ -> failwith "Expected CreateInvoiceCommand"
        }

    let processCallback envelope =
        task {
            match envelope.message with
            | InvoicePostedEvent result ->
                let! callbackResponse = postResult envelope result
                let! _ = save callbackArchive (nextEnvelope ":callback-result" envelope (InvoiceResultPostedEvent callbackResponse))
                if callbackResponse.httpStatusCode < 200 || callbackResponse.httpStatusCode > 299 then
                    failwithf "Invoice result POST returned HTTP %d" callbackResponse.httpStatusCode
            | _ -> failwith "Expected InvoicePostedEvent"
        }

    let configure (processor : ServiceBusProcessor) handleEnvelope =
        let handle (args : ProcessMessageEventArgs) =
            task {
                try
                    let envelope = decode args
                    do! handleEnvelope envelope
                    do! args.CompleteMessageAsync args.Message
                with error ->
                    logger.LogError(error, "Invoice workflow failed for message {messageId}", args.Message.MessageId)
                    do! args.AbandonMessageAsync args.Message
            } :> Task
        let handleError (args : ProcessErrorEventArgs) =
            logger.LogError(args.Exception, "Invoice workflow Service Bus error")
            Task.CompletedTask
        processor.add_ProcessMessageAsync(Func<_, _>(handle))
        processor.add_ProcessErrorAsync(Func<_, _>(handleError))

    override _.ExecuteAsync(stoppingToken : CancellationToken) =
        task {
            let! _ = customerArchive.CreateIfNotExistsAsync(cancellationToken = stoppingToken)
            let! _ = invoiceArchive.CreateIfNotExistsAsync(cancellationToken = stoppingToken)
            let! _ = callbackArchive.CreateIfNotExistsAsync(cancellationToken = stoppingToken)
            configure customerProcessor processCustomer
            configure invoiceProcessor processInvoice
            configure callbackProcessor processCallback
            do! customerProcessor.StartProcessingAsync stoppingToken
            do! invoiceProcessor.StartProcessingAsync stoppingToken
            do! callbackProcessor.StartProcessingAsync stoppingToken
            try
                do! Task.Delay(Timeout.Infinite, stoppingToken)
            with :? OperationCanceledException -> ()
            do! customerProcessor.StopProcessingAsync()
            do! invoiceProcessor.StopProcessingAsync()
            do! callbackProcessor.StopProcessingAsync()
        }