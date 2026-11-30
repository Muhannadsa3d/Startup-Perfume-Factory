namespace PerfumeFactory.Data.Entities;

public enum ItemKind { RawMaterial, Packaging, FinishedGood }
public enum PartyType { Customer, Supplier, Both }
public enum InvoiceType { Sale, Purchase }
public enum InvoiceStatus { Draft, Posted, Cancelled }
public enum MovementType { In, Out, Adjustment }
public enum MovementSource { Purchase, Sale, OpeningBalance, RecordedProduction, StockCount, Other }
public enum PaymentDirection { In, Out }
public enum PaymentMethod { Cash, BankTransfer, Other }
