using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wms.Domain.Stocktake;
using Wms.Infrastructure.Persistence.Converters;

namespace Wms.Infrastructure.Persistence.Inventory.Configurations;

/// <summary>dbo.StocktakePlan 映射。</summary>
internal sealed class StocktakePlanConfiguration : IEntityTypeConfiguration<StocktakePlan>
{
    public void Configure(EntityTypeBuilder<StocktakePlan> builder)
    {
        builder.ToTable("StocktakePlan");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).UseIdentityColumn();

        builder.Property(x => x.PlanNo).HasMaxLength(32).IsRequired();
        builder.Property(x => x.PlanName).HasMaxLength(100);
        builder.Property(x => x.WarehouseId).IsRequired();
        builder.Property(x => x.ZoneId);
        builder.Property(x => x.StocktakeMode).HasConversion<byte>().IsRequired();
        builder.Property(x => x.BlindCount).IsRequired();
        builder.Property(x => x.Status).HasConversion<byte>().IsRequired();
        builder.Property(x => x.PlannedDate).HasColumnType("date");
        builder.Property(x => x.StartedAt).HasColumnType("datetime2(3)");
        builder.Property(x => x.CompletedAt).HasColumnType("datetime2(3)");
        builder.Property(x => x.Remark).HasMaxLength(500);

        builder.Property(x => x.CreatedAt).HasColumnType("datetime2(3)");
        builder.Property(x => x.CreatedBy).HasMaxLength(50);

        // StocktakePlan 表只有 CreatedAt/CreatedBy，没有 UpdatedAt/UpdatedBy 列。
        // 不 Ignore 会报"列名 'UpdatedAt' 无效"（真实踩过）。
        builder.Ignore(x => x.UpdatedAt);
        builder.Ignore(x => x.UpdatedBy);

        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasIndex(x => x.PlanNo).IsUnique().HasDatabaseName("UQ_StocktakePlan_No");

        builder.HasMany(x => x.Tasks)
            .WithOne()
            .HasForeignKey(task => task.StocktakePlanId)
            .HasConstraintName("FK_StocktakeTask_Plan")
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation(x => x.Tasks).UsePropertyAccessMode(PropertyAccessMode.Field);

        // AllLines 是"跨任务汇总"的只读投影，不是导航属性。
        // 不 Ignore 的话 EF 会把它当集合导航，报
        // "does not implement ICollection<StocktakeLine>"（真实踩过）。
        builder.Ignore(x => x.AllLines);
    }
}

/// <summary>dbo.StocktakeTask 映射。</summary>
internal sealed class StocktakeTaskConfiguration : IEntityTypeConfiguration<StocktakeTask>
{
    public void Configure(EntityTypeBuilder<StocktakeTask> builder)
    {
        builder.ToTable("StocktakeTask");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).UseIdentityColumn();

        builder.Property(x => x.StocktakePlanId).IsRequired();
        builder.Property(x => x.TaskNo).HasMaxLength(32).IsRequired();
        builder.Property(x => x.ZoneId).IsRequired();
        builder.Property(x => x.LocationId);
        builder.Property(x => x.AssigneeId);
        builder.Property(x => x.Status).HasConversion<byte>().IsRequired();
        builder.Property(x => x.StartedAt).HasColumnType("datetime2(3)");
        builder.Property(x => x.CompletedAt).HasColumnType("datetime2(3)");

        builder.Property(x => x.CreatedAt)
            .HasColumnType("datetime2(3)")
            .HasDefaultValueSql("SYSDATETIME()")
            .ValueGeneratedOnAdd();

        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasIndex(x => x.TaskNo).IsUnique().HasDatabaseName("UQ_StocktakeTask_No");

        builder.HasMany(x => x.Lines)
            .WithOne()
            .HasForeignKey(line => line.StocktakeTaskId)
            .HasConstraintName("FK_StocktakeLine_Task")
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation(x => x.Lines).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

/// <summary>
/// dbo.StocktakeLine 映射。
///
/// <c>VarianceQuantity</c> 是数据库计算列（PERSISTED），
/// 必须标成 <c>ValueGeneratedOnAddOrUpdate</c> + <c>HasComputedColumnSql</c>，
/// 否则 EF 会尝试 INSERT 它 —— 而 SQL Server 不允许写计算列。
/// </summary>
internal sealed class StocktakeLineConfiguration : IEntityTypeConfiguration<StocktakeLine>
{
    public void Configure(EntityTypeBuilder<StocktakeLine> builder)
    {
        builder.ToTable("StocktakeLine");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).UseIdentityColumn();

        builder.Property(x => x.StocktakeTaskId).IsRequired();
        builder.Property(x => x.BalanceId);
        builder.Property(x => x.LabelId);
        builder.Property(x => x.MaterialId).IsRequired();
        builder.Property(x => x.LocationId).IsRequired();
        builder.Property(x => x.BatchNo).HasMaxLength(50);
        builder.Property(x => x.UnitCode).HasMaxLength(16).IsRequired();
        builder.Property(x => x.Status).HasConversion<byte>().IsRequired();
        builder.Property(x => x.Remark).HasMaxLength(200);

        builder.Property(x => x.BookQuantity)
            .HasConversion(QuantityConverter.Instance)
            .HasPrecision(QuantityConverter.Precision, QuantityConverter.Scale)
            .IsRequired();

        // 可空数量：未盘时为 NULL，EF 对可空属性只在非空时套转换器
        builder.Property(x => x.CountedQuantity)
            .HasConversion(QuantityConverter.Instance)
            .HasPrecision(QuantityConverter.Precision, QuantityConverter.Scale);

        builder.Property(x => x.RecheckQuantity)
            .HasConversion(QuantityConverter.Instance)
            .HasPrecision(QuantityConverter.Precision, QuantityConverter.Scale);

        builder.Property(x => x.VarianceQuantity)
            .HasPrecision(QuantityConverter.Precision, QuantityConverter.Scale)
            .HasComputedColumnSql("[CountedQuantity] - [BookQuantity]", stored: true);

        builder.Property(x => x.SnapshotAt).HasColumnType("datetime2(3)");
        builder.Property(x => x.CountedAt).HasColumnType("datetime2(3)");
        builder.Property(x => x.CountedBy);
        builder.Property(x => x.RecheckedBy);
        builder.Property(x => x.RecheckedAt).HasColumnType("datetime2(3)");
        builder.Property(x => x.RowVersion).IsRowVersion();
    }
}
