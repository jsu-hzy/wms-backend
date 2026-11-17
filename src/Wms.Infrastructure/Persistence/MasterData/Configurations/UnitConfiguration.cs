using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wms.Domain.MasterData;

namespace Wms.Infrastructure.Persistence.MasterData.Configurations;

/// <summary>
/// dbo.Unit 的映射。
///
/// 注意主键是业务编码而不是自增 Id —— 这类"编码型主数据"改编码等于换了一个东西，
/// 所以主键即编码，不允许 UPDATE 主键。
/// </summary>
internal sealed class UnitConfiguration : IEntityTypeConfiguration<Unit>
{
    public void Configure(EntityTypeBuilder<Unit> builder)
    {
        builder.ToTable("Unit");

        builder.HasKey(x => x.UnitCode);

        builder.Property(x => x.UnitCode).HasMaxLength(16).IsRequired();
        builder.Property(x => x.UnitName).HasMaxLength(32).IsRequired();

        // tinyint：0~255 足够，用 byte 而不是 int，避免有人写 DecimalPlaces = 4_000_000
        //
        // 这里**刻意不用 HasDefaultValue**（全项目一致）：
        // EF 判断"这个属性用户有没有赋值"靠的是 CLR 默认值（bool=false、byte=0）。
        // 一旦配了 HasDefaultValue(true)，创建 IsActive=false 的单位时，
        // EF 会认为"没赋值"而省略该列，数据库再套默认值 1 —— 想停用却存成启用，且不报错。
        // 数据库里的 DEFAULT 保留给 SQL 直插/脚本用，EF 写入一律显式带上真实值。
        builder.Property(x => x.DecimalPlaces).IsRequired();
        builder.Property(x => x.IsActive).IsRequired();

        // datetime2(3)：毫秒精度。用 datetime 会在 23:59:59.997 进位，跨天统计出错
        builder.Property(x => x.CreatedAt).HasColumnType("datetime2(3)");
        builder.Property(x => x.CreatedBy).HasMaxLength(50).HasDefaultValue("system");
        builder.Property(x => x.UpdatedAt).HasColumnType("datetime2(3)");
        builder.Property(x => x.UpdatedBy).HasMaxLength(50);

        // rowversion：数据库生成，EF 用它做并发令牌
        builder.Property(x => x.RowVersion).IsRowVersion();
    }
}
