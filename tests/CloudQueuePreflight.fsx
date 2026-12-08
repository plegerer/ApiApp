#r "../WorkerApp/bin/Debug/net10.0/Azure.Messaging.ServiceBus.dll"
#r "../WorkerApp/bin/Debug/net10.0/Azure.Core.dll"
#r "../WorkerApp/bin/Debug/net10.0/Azure.Core.Amqp.dll"

open System.IO
open System.Text.Json
open System.Threading.Tasks
open Azure.Messaging.ServiceBus
open Azure.Messaging.ServiceBus.Administration

let variables =
    let settings = JsonDocument.Parse(File.ReadAllText "WorkerApp/Properties/launchSettings.json")
    settings.RootElement.GetProperty("profiles").GetProperty("WorkerApp").GetProperty("environmentVariables")
let connection = variables.GetProperty("SERVICEBUS_CONNECTION_STRING").GetString()
let queues = [ "upsert-invoice-customer-command"; "create-invoice-command"; "invoice-posted-event"; "update-zvr-command"; "get-doc-intel-command" ]
let admin = new ServiceBusAdministrationClient(connection)
let client = new ServiceBusClient(connection)
let missing = ResizeArray<string>()
let nonEmpty = ResizeArray<string>()
let check =
    task {
        for queue in queues do
            let! exists = admin.QueueExistsAsync(queue)
            if not exists.Value then
                missing.Add queue
            else
                let receiver = client.CreateReceiver(queue)
                let! messages = receiver.PeekMessagesAsync(1)
                do! receiver.DisposeAsync().AsTask()
                if messages.Count > 0 then nonEmpty.Add queue
        do! client.DisposeAsync().AsTask()
    }
check |> Async.AwaitTask |> Async.RunSynchronously
for queue in missing do printfn "Missing queue: %s" queue
for queue in nonEmpty do printfn "Queue not empty: %s" queue
if missing.Count > 0 || nonEmpty.Count > 0 then failwith "Preflight failed; WorkerApp will not be started"
printfn "Preflight passed: all five input queues exist and are empty"
