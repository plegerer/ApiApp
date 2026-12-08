namespace Shared.Messaging

open System
open Thoth.Json.Net

// ======================================================
// DOMAIN TYPES
// ======================================================

type InvoiceCustomer =
    { customerNumber : string
      zvr : string
      officeFirstName : string option
      officeLastName : string option
      officeEmail : string option
      name : string
      street : string
      postalCode : string
      city : string
      country : string
      iban : string option
      bic : string option
      accountHolder : string option
      o : int
      ao : int
      a : int
      e : int
      j : int
      meldejahr : int
      befreitBis : int option }

module InvoiceCustomer =
    let encoder (customer : InvoiceCustomer) =
        Encode.object
            [ "customerNumber", Encode.string customer.customerNumber
              "zvr", Encode.string customer.zvr
              "geschaeftstelle_vorname", Encode.option Encode.string customer.officeFirstName
              "geschaeftstelle_nachname", Encode.option Encode.string customer.officeLastName
              "geschaeftstelle_email", Encode.option Encode.string customer.officeEmail
              "name", Encode.string customer.name
              "street", Encode.string customer.street
              "postalCode", Encode.string customer.postalCode
              "city", Encode.string customer.city
              "country", Encode.string customer.country
              "iban", Encode.option Encode.string customer.iban
              "bic", Encode.option Encode.string customer.bic
              "accountHolder", Encode.option Encode.string customer.accountHolder
              "o", Encode.int customer.o
              "ao", Encode.int customer.ao
              "a", Encode.int customer.a
              "e", Encode.int customer.e
              "j", Encode.int customer.j
              "meldejahr", Encode.int customer.meldejahr
              "befreit_bis", Encode.option Encode.int customer.befreitBis ]

    let decoder : Decoder<InvoiceCustomer> =
        Decode.object (fun get ->
            { customerNumber = get.Required.Field "customerNumber" Decode.string
              zvr = get.Required.Field "zvr" Decode.string
              officeFirstName = get.Optional.Field "geschaeftstelle_vorname" Decode.string
              officeLastName = get.Optional.Field "geschaeftstelle_nachname" Decode.string
              officeEmail = get.Optional.Field "geschaeftstelle_email" Decode.string
              name = get.Required.Field "name" Decode.string
              street = get.Required.Field "street" Decode.string
              postalCode = get.Required.Field "postalCode" Decode.string
              city = get.Required.Field "city" Decode.string
              country = get.Required.Field "country" Decode.string
              iban = get.Optional.Field "iban" Decode.string
              bic = get.Optional.Field "bic" Decode.string
              accountHolder = get.Optional.Field "accountHolder" Decode.string
              o = get.Required.Field "o" Decode.int
              ao = get.Required.Field "ao" Decode.int
              a = get.Required.Field "a" Decode.int
              e = get.Required.Field "e" Decode.int
              j = get.Required.Field "j" Decode.int
              meldejahr = get.Required.Field "meldejahr" Decode.int
              befreitBis = get.Optional.Field "befreit_bis" Decode.int })

type InvoiceCommand =
    { year : int; final : bool; customer : InvoiceCustomer; customerUid : string option; updatedCustomer : string option; requestedAt : DateTime }

module InvoiceCommand =
        let encoder (command : InvoiceCommand) =
                Encode.object
                        [ "year", Encode.int command.year;
                            "final", Encode.bool command.final;
                            "customer", InvoiceCustomer.encoder command.customer;
                            "customerUid", Encode.option Encode.string command.customerUid;
                            "updatedCustomer", Encode.option Encode.string command.updatedCustomer;
                            "requestedAt", Encode.datetime command.requestedAt ]

        let decoder : Decoder<InvoiceCommand> =
                Decode.object (fun get ->
                        { year = get.Required.Field "year" Decode.int;
                            final = get.Required.Field "final" Decode.bool;
                            customer = get.Required.Field "customer" InvoiceCustomer.decoder;
                            customerUid = get.Optional.Field "customerUid" Decode.string;
                            updatedCustomer = get.Optional.Field "updatedCustomer" Decode.string;
                            requestedAt = get.Required.Field "requestedAt" Decode.datetimeUtc })

type InvoicePostedEvent =
    { zvr : string; year : int; amount : decimal; success : bool; invoiceUid : string; final : bool }

module InvoicePostedEvent =
    let encoder (event : InvoicePostedEvent) =
        Encode.object [ "zvr", Encode.string event.zvr; "year", Encode.int event.year; "amount", Encode.decimal event.amount; "success", Encode.bool event.success; "invoiceUid", Encode.string event.invoiceUid; "final", Encode.bool event.final ]

    let callbackEncoder (event : InvoicePostedEvent) =
        Encode.object [ "zvr", Encode.string event.zvr; "year", Encode.int event.year; "amount", Encode.float (float event.amount); "success", Encode.bool event.success ]

    let decoder : Decoder<InvoicePostedEvent> =
        Decode.object (fun get ->
            { zvr = get.Required.Field "zvr" Decode.string; year = get.Required.Field "year" Decode.int; amount = get.Required.Field "amount" Decode.decimal; success = get.Required.Field "success" Decode.bool; invoiceUid = get.Required.Field "invoiceUid" Decode.string; final = get.Required.Field "final" Decode.bool })

type InvoiceResultPostedEvent =
    { messageId : string; httpStatusCode : int; httpReasonPhrase : string; jsonResponse : string }

module InvoiceResultPostedEvent =
    let encoder (event : InvoiceResultPostedEvent) =
        Encode.object
            [ "messageId", Encode.string event.messageId
              "httpStatusCode", Encode.int event.httpStatusCode
              "httpReasonPhrase", Encode.string event.httpReasonPhrase
              "jsonResponse", Encode.string event.jsonResponse ]

    let decoder : Decoder<InvoiceResultPostedEvent> =
        Decode.object (fun get ->
            { messageId = get.Required.Field "messageId" Decode.string
              httpStatusCode = get.Required.Field "httpStatusCode" Decode.int
              httpReasonPhrase = get.Required.Field "httpReasonPhrase" Decode.string
              jsonResponse = get.Required.Field "jsonResponse" Decode.string })

type UpdateZvrCommand =
    { zvr : string }

module UpdateZvrCommand =

    let encoder (x : UpdateZvrCommand) =
        Encode.object
            [ "zvr", Encode.string x.zvr
              ]

    let decoder : Decoder<UpdateZvrCommand> =
        Decode.object (fun get ->
            { zvr =
                get.Required.Field "zvr" Decode.string

            })

// ------------------------------------------------------

type GetDocIntelCommand =
    { zvr : string
      uri : string }

module GetDocIntelCommand =

    let encoder (x : GetDocIntelCommand) =
        Encode.object [ 
                "zvr", Encode.string x.zvr
                "uri", Encode.string x.uri ]

    let decoder : Decoder<GetDocIntelCommand> =
        Decode.object (fun get ->
            { uri = get.Required.Field "uri" Decode.string
              zvr = get.Required.Field "zvr" Decode.string })

// ------------------------------------------------------

type ZvrFunktionaere = {
    Funktion : string
    Nachname : string
    Vorname : string
    GueltigBis : DateTimeOffset
}

module ZvrFunktionaere =

    let encoder (x : ZvrFunktionaere) =
        Encode.object [
            "funktion", Encode.string x.Funktion
            "nachname", Encode.string x.Nachname
            "vorname", Encode.string x.Vorname
            "gueltigBis", Encode.datetimeOffset x.GueltigBis
        ]

    let decoder : Decoder<ZvrFunktionaere> =
        Decode.object (fun get ->
            {
                Funktion = get.Required.Field "funktion" Decode.string
                Nachname = get.Required.Field "nachname" Decode.string
                Vorname = get.Required.Field "vorname" Decode.string
                GueltigBis = get.Required.Field "gueltigBis" Decode.datetimeOffset
            })

type Address = {
    Formatted : string
    City: string option
    Country : string option
    PostalCode : string option
    StreetAddress : string option
}

module Address =

    let encoder (x : Address) =
        Encode.object [
            "formatted", Encode.string x.Formatted

            "city",
            x.City
            |> Option.map Encode.string
            |> Option.defaultValue Encode.nil

            "country",
            x.Country
            |> Option.map Encode.string
            |> Option.defaultValue Encode.nil

            "postalCode",
            x.PostalCode
            |> Option.map Encode.string
            |> Option.defaultValue Encode.nil

            "streetAddress",
            x.StreetAddress
            |> Option.map Encode.string
            |> Option.defaultValue Encode.nil
        ]

    let decoder : Decoder<Address> =
        Decode.object (fun get ->
            {
                Formatted = get.Required.Field "formatted" Decode.string
                City = get.Optional.Field "city" Decode.string
                Country = get.Optional.Field "country" Decode.string
                PostalCode = get.Optional.Field "postalCode" Decode.string
                StreetAddress = get.Optional.Field "streetAddress" Decode.string
            })

type ZvrUpdatePostedEvent = {
    Stichtag : DateTimeOffset
    Zvr : string
    Vereinsname : string
    Zustelladresse : Address option
    Co : string option
    Sitz : string
    ZvrFunktionaere : ZvrFunktionaere list
}

module ZvrUpdatePostedEvent =

    let encoder (x : ZvrUpdatePostedEvent) =
        Encode.object [

            "stichtag", Encode.datetimeOffset x.Stichtag
            "zvr", Encode.string x.Zvr
            "vereinsname", Encode.string x.Vereinsname
            "zustelladresse",
            x.Zustelladresse
            |> Option.map Address.encoder
            |> Option.defaultValue Encode.nil
            "co",
            x.Co
            |> Option.map Encode.string
            |> Option.defaultValue Encode.nil
            "sitz",
            Encode.string x.Sitz
            "zvrFunktionaere",
            x.ZvrFunktionaere
            |> List.map ZvrFunktionaere.encoder
            |> Encode.list
        ]

    let decoder : Decoder<ZvrUpdatePostedEvent> =
        Decode.object (fun get ->

            {
                Stichtag = get.Required.Field "stichtag" Decode.datetimeOffset
                Zvr = get.Required.Field "zvr" Decode.string

                Vereinsname =
                    get.Required.Field
                        "vereinsname"
                        Decode.string

                Zustelladresse =
                    get.Optional.Field
                        "zustelladresse"
                        Address.decoder

                Co =
                    get.Optional.Field
                        "co"
                        Decode.string

                Sitz =
                    get.Required.Field
                        "sitz"
                        Decode.string

                ZvrFunktionaere =
                    get.Required.Field
                        "zvrFunktionaere"
                        (Decode.list ZvrFunktionaere.decoder)
            })

// ======================================================
// MESSAGE
// ======================================================

type Message =
    | UpdateZvrCommand of UpdateZvrCommand
    | GetDocIntelCommand of GetDocIntelCommand
    | ZvrUpdatePostedEvent of ZvrUpdatePostedEvent
    | UpsertInvoiceCustomerCommand of InvoiceCommand
    | CreateInvoiceCommand of InvoiceCommand
    | InvoicePostedEvent of InvoicePostedEvent
    | InvoiceResultPostedEvent of InvoiceResultPostedEvent

module Message =

    let messageType =
        function
        | UpdateZvrCommand _ ->
            "UpdateZvrCommand"

        | GetDocIntelCommand _ ->
            "GetDocIntelCommand"

        | ZvrUpdatePostedEvent _ ->
            "ZvrUpdatePostedEvent"

        | UpsertInvoiceCustomerCommand _ -> "UpsertInvoiceCustomerCommand"
        | CreateInvoiceCommand _ -> "CreateInvoiceCommand"
        | InvoicePostedEvent _ -> "InvoicePostedEvent"
        | InvoiceResultPostedEvent _ -> "InvoiceResultPostedEvent"

    let payloadEncoder =
        function
        | UpdateZvrCommand x ->
            UpdateZvrCommand.encoder x

        | GetDocIntelCommand x ->
            GetDocIntelCommand.encoder x

        | ZvrUpdatePostedEvent x ->
            ZvrUpdatePostedEvent.encoder x

        | UpsertInvoiceCustomerCommand x
        | CreateInvoiceCommand x -> InvoiceCommand.encoder x

        | InvoicePostedEvent x -> InvoicePostedEvent.encoder x
        | InvoiceResultPostedEvent x -> InvoiceResultPostedEvent.encoder x

    let payloadDecoder messageType : Decoder<Message> =

        match messageType with

        | "UpdateZvrCommand" ->
            UpdateZvrCommand.decoder
            |> Decode.map UpdateZvrCommand

        | "GetDocIntelCommand" ->
            GetDocIntelCommand.decoder
            |> Decode.map GetDocIntelCommand

        | "ZvrUpdatePostedEvent" ->
            ZvrUpdatePostedEvent.decoder
            |> Decode.map ZvrUpdatePostedEvent

        | "UpsertInvoiceCustomerCommand" ->
            InvoiceCommand.decoder |> Decode.map UpsertInvoiceCustomerCommand

        | "CreateInvoiceCommand" ->
            InvoiceCommand.decoder |> Decode.map CreateInvoiceCommand

        | "InvoicePostedEvent" ->
            InvoicePostedEvent.decoder |> Decode.map InvoicePostedEvent

        | "InvoiceResultPostedEvent" ->
            InvoiceResultPostedEvent.decoder |> Decode.map InvoiceResultPostedEvent

        | x ->
            Decode.fail $"Unknown messageType '{x}'"

    let encodePayloadToString (m:Message) = payloadEncoder m |> Encode.toString 4

// ======================================================
// METADATA
// ======================================================

type Metadata =
    { messageId : string
      correlationId : string
      causationId : string option
      createdAt : DateTime
      schemaVersion : int }

module Metadata =

    let encoder (x : Metadata) =
        Encode.object
            [ "messageId",
              Encode.string x.messageId

              "correlationId",
              Encode.string x.correlationId

              "causationId",
              Encode.option Encode.string x.causationId

              "createdAt",
              Encode.datetime x.createdAt

              "schemaVersion",
              Encode.int x.schemaVersion ]

    let decoder : Decoder<Metadata> =
        Decode.object (fun get ->
            { messageId =
                get.Required.Field
                    "messageId"
                    Decode.string

              correlationId =
                get.Required.Field
                    "correlationId"
                    Decode.string

              causationId =
                get.Optional.Field
                    "causationId"
                    Decode.string

              createdAt =
                get.Required.Field
                    "createdAt"
                    Decode.datetimeUtc

              schemaVersion =
                get.Required.Field
                    "schemaVersion"
                    Decode.int })

// ======================================================
// ENVELOPE
// ======================================================

type Envelope =
    { meta : Metadata
      message : Message }

module Envelope =

    let encoder (x : Envelope) =

        let messageType =
            Message.messageType x.message

        let payload =
            Message.payloadEncoder x.message

        Encode.object
            [ "meta",
              Encode.object
                  [ "messageType",
                    Encode.string messageType

                    "messageId",
                    Encode.string x.meta.messageId

                    "correlationId",
                    Encode.string x.meta.correlationId

                    "causationId",
                    Encode.option
                        Encode.string
                        x.meta.causationId

                    "createdAt",
                    Encode.datetime x.meta.createdAt

                    "schemaVersion",
                    Encode.int x.meta.schemaVersion ]

              "payload", payload ]

    let decoder : Decoder<Envelope> =

        Decode.object (fun get ->

            let meta =
                get.Required.Field "meta" Metadata.decoder

            let messageType =
                get.Required.At
                    [ "meta"; "messageType" ]
                    Decode.string

            let payload =
                get.Required.Field
                    "payload"
                    (Message.payloadDecoder messageType)

            { meta = meta
              message = payload })

    let encodeToString
        (x : Envelope) =

        encoder x
        |> Encode.toString 4

    let decodeFromString
        (json : string) =

        Decode.fromString decoder json

    


