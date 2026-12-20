using Microsoft.EntityFrameworkCore;

namespace Payments.Api.Data;

public class PaymentsDb(DbContextOptions<PaymentsDb> options) : DbContext(options)
{
    public DbSet<Company> Companies => Set<Company>();
    public DbSet<User> Users => Set<User>();
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<PaymentEvent> PaymentEvents => Set<PaymentEvent>();
    public DbSet<DailySpend> DailySpend => Set<DailySpend>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Company>(e => { e.ToTable("Companies"); e.Property(x => x.Name).HasMaxLength(200); });

        b.Entity<User>(e =>
        {
            e.ToTable("Users");
            e.Property(x => x.Name).HasMaxLength(100);
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.NoAction);
        });

        b.Entity<Account>(e =>
        {
            e.ToTable("Accounts");
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Currency).HasColumnType("char(3)");
            e.Property(x => x.DailyLimit).HasColumnType("decimal(19,4)");
            e.Property(x => x.TimeZoneId).HasMaxLength(64);
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.NoAction);
        });

        b.Entity<Payment>(e =>
        {
            e.ToTable("Payments", t =>
            {
                t.HasCheckConstraint("CK_Payments_Amount", "[Amount] > 0");
                t.HasCheckConstraint("CK_Payments_ApproverNotCreator", "[ApprovedBy] IS NULL OR [ApprovedBy] <> [CreatedBy]");
                t.HasCheckConstraint("CK_Payments_StatusApproval",
                    "([Status] = 'Released' AND [ApprovedBy] IS NOT NULL AND [ReleasedAt] IS NOT NULL) OR ([Status] = 'AwaitingApproval' AND [ApprovedBy] IS NULL)");
            });
            e.Property(x => x.Amount).HasColumnType("decimal(19,4)");
            e.Property(x => x.Currency).HasColumnType("char(3)");
            e.Property(x => x.SupplierName).HasMaxLength(200);
            e.Property(x => x.SupplierBankRef).HasMaxLength(64);
            e.Property(x => x.Reference).HasMaxLength(140);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.IdempotencyKey).HasMaxLength(100);
            e.Property(x => x.RequestHash).HasColumnType("char(64)");
            e.HasIndex(x => new { x.CompanyId, x.IdempotencyKey }).IsUnique();
            e.HasOne<Company>().WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.NoAction);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.NoAction);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedBy).OnDelete(DeleteBehavior.NoAction);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.ApprovedBy).OnDelete(DeleteBehavior.NoAction);
        });

        b.Entity<PaymentEvent>(e =>
        {
            e.ToTable("PaymentEvents");
            e.Property(x => x.Type).HasMaxLength(30);
            e.Property(x => x.Reason).HasMaxLength(500);
            e.HasOne<Payment>().WithMany().HasForeignKey(x => x.PaymentId).OnDelete(DeleteBehavior.NoAction);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.ActorUserId).OnDelete(DeleteBehavior.NoAction);
        });

        b.Entity<DailySpend>(e =>
        {
            e.ToTable("DailySpend", t => t.HasCheckConstraint("CK_DailySpend_Spent", "[Spent] >= 0"));
            e.HasKey(x => new { x.AccountId, x.LocalDay });
            e.Property(x => x.Spent).HasColumnType("decimal(19,4)");
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.NoAction);
        });
    }
}
