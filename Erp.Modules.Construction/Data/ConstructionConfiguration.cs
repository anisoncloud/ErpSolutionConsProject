using Erp.Modules.Construction.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Erp.Modules.Construction.Data
{
    public class ConstructionConfiguration : IEntityTypeConfiguration<Project>
    {
        public const string Schema = "con";

        public void Configure(EntityTypeBuilder<Project> b)
        {
            b.ToTable("Project", Schema, t => t.HasCheckConstraint("CK_Project_Budget", "[Budget] >= 0"));
            b.Property(x => x.Code).HasMaxLength(Project.CodeMax).IsRequired();
            b.Property(x => x.Name).HasMaxLength(150).IsRequired();
            b.Property(x => x.Address).HasMaxLength(300);
            b.Property(x => x.ClientName).HasMaxLength(150);
            b.Property(x => x.Budget).HasPrecision(18, 2);
            b.Property(x => x.Notes).HasMaxLength(1000);
            b.Property(x => x.Status).HasConversion<int>();
            b.Property(x => x.CreatedBy).HasMaxLength(256);
            b.Property(x => x.UpdatedBy).HasMaxLength(256);
            b.Property(x => x.RowVersion).IsRowVersion();
            b.Ignore(x => x.IsOpen);
            b.HasIndex(x => x.Code).IsUnique().HasFilter("[IsDeleted] = 0");
            b.HasIndex(x => x.WarehouseId).IsUnique().HasFilter("[WarehouseId] IS NOT NULL AND [IsDeleted] = 0");
        }
    }
}
