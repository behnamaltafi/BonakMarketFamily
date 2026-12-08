# PaymentApplied automation

ERP now subscribes to the existing versioned PaymentGateway payment.applied event (consumer erp.payment-applied). PaymentGateway OnlinePaymentSettlementService already saves the verified payment, native Paid state and Outbox row in a single transaction. No producer changes or native OrderPaidEvent handler. The existing Messaging processor delivers locally and owns the transaction. The handler validates envelope identity, reloads PaymentAttempt and native order, validates exact full-rial amount, original order/customer/store identity, verified/applied/reserved state and native transaction references, and reserves ERP order intent within that SAME inbox transaction. No HTTP, independent context or transaction commit in handler. SQL Server HOLDLOCK/UPDLOCK reservation serializes the global order GUID with operator/manual writes. Identical payment enrollment is idempotent; conflicting existing manual/legacy reservation fails for review instead of creating another order. After commit the existing ERP scheduler dispatches the Queued order once, rechecking payment, store policy, route and request evidence. An uncertain POST is never retried. No existing public API changes.

## Store activation

ERP now declares project/module dependencies on existing Messaging and PaymentGateway (which itself depends on StorefrontApi); no external packages. Install/enable dependencies before ERP deployment and verify existing optional-module installation workflows. Configure a trusted store-specific policy in application configuration (not from the event or storefront request):

```json
{
  "BonakMarket": {
    "ERP": {
      "PaymentAutomation": {
        "Stores": {
          "1": {
            "Enabled": false,
            "SaleUnitsAndDefaultsVerified": false,
            "ApprovedFromUtc": null,
            "CompanyCode": null,
            "SourceCode": null,
            "BusinessTimeZone": "Asia/Tehran",
            "EnableReceipt": false,
            "GatewayCaptureAccountingApproved": false,
            "MerchantAccountId": null,
            "BankAccountId": null,
            "ReceiptCurrencyCode": null
          }
        }
      }
    }
  }
}
```

All defaults disabled. For automatic accounting receipts finance must explicitly approve recording a verified gateway capture in the mapped clearing account (GatewayCaptureAccountingApproved). A gateway payment success is not proof of funds credited to a bank account; if actual bank credit is required, leave receipt automation off until bank reconciliation is integrated. Choose a real store ID, exact company/source, an explicit activation instant and verified business timezone. Only orders created AND paid after that instant qualify, with an existing linked ERP customer, simple mapped products and verified historical sale-unit mapping. Existing order write flag and routes must also be enabled. Historical orders and other payment methods are not automatically enrolled. While disabled, events are acknowledged without enrollment; there is no automatic replay/backfill on activation. Failures with enabled policy are surfaced through native Inbox retries/dead-letter; fix configuration/mapping before an authorized retry. Existing customer registration policy is unchanged. When receipt automation is separately enabled, the same inbox transaction reserves an AwaitingInvoice receipt intent by payment GUID. See README.receipt-automation.md. Pending/unknown effects are never retried. No ERP writes executed during development.

| Requirement | Native source | Reuse decision | Verification |
|---|---|---|---|
| Atomic payment event | PaymentGateway/Services/OnlinePaymentSettlementService.cs, PaymentAppliedOutbox.cs, Contracts/PaymentAppliedMessage.cs | Existing message/version; no additional producer | envelope validation, native payment identity |
| Local consumption | Messaging/Contracts/IMessageHandler.cs, Services/InboxProcessor.cs | Same context/transaction, no remote work | rollback and duplicate reservation SQL tests |
| ERP order | ERP/Services/ErpNativeOrderQueue.cs, ErpSalesWriteJournal.cs, ErpNativeOrderGuard.cs | Existing queue and single submission guard | paid/source/quantity policy, activation and route change |
| ERP settings | Existing server configuration, ERP connection route and provider settings | Explicit store binding; independent opt-in; no client-supplied tenant/source | disabled policy, changed fingerprint |
| Finance | Varanegar PDF section 11 | Receipt automation separately controlled; reuse combined receipt/settlement endpoint | exact amount, invoice identity, no duplicate settlement and actual ERP verification |

Build, module installation, isolated SQL Server transaction tests and real non-production ERP contract verification are required before enabling.
