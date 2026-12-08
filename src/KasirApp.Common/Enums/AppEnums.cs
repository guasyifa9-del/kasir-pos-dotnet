namespace KasirApp.Common.Enums
{
    public enum UserRoleEnum
    {
        Admin = 1,
        Manager = 2,
        Supervisor = 3,
        Kasir = 4,
        Gudang = 5,
        Sales = 6
    }

    public enum PaymentMethodEnum
    {
        Cash = 1,
        DebitCard = 2,
        CreditCard = 3,
        EWallet = 4, // GoPay, OVO, QRIS
        BankTransfer = 5,
        CustomerCredit = 6, // Piutang
        Deposit = 7
    }

    public enum TransactionStatusEnum
    {
        Selesai = 1,
        Pending = 2,
        Void = 3,
        Returned = 4
    }

    public enum ItemTypeEnum
    {
        Barang = 1,
        Jasa = 2,
        Rakitan = 3,
        NonInventory = 4
    }

    public enum HutangPiutangTypeEnum
    {
        Hutang = 1,
        Piutang = 2
    }

}
