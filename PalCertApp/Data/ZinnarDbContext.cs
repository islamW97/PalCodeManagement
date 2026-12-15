using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore;
using PostalCode.Models;

namespace PostalCode.Data;

public partial class ZinnarDbContext : DbContext
{
    public ZinnarDbContext()
    {
    }

    public ZinnarDbContext(DbContextOptions<ZinnarDbContext> options)
        : base(options)
    {
    }

    public virtual DbSet<AspNetRole> AspNetRoles { get; set; }

    public virtual DbSet<AspNetRoleClaim> AspNetRoleClaims { get; set; }

    public virtual DbSet<AspNetUser> AspNetUsers { get; set; }

    public virtual DbSet<AspNetUserClaim> AspNetUserClaims { get; set; }

    public virtual DbSet<AspNetUserLogin> AspNetUserLogins { get; set; }

    public virtual DbSet<AspNetUserToken> AspNetUserTokens { get; set; }

    public virtual DbSet<BuildingCreatorMapping> BuildingCreatorMappings { get; set; }

    public virtual DbSet<Postal> Postals { get; set; }

    public virtual DbSet<Models.PostalCode> PostalCodes { get; set; }
    public virtual DbSet<Zone> Zones { get; set; }

//    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
//#warning To protect potentially sensitive information in your connection string, you should move it out of source code. You can avoid scaffolding the connection string by using the Name= syntax to read it from configuration - see https://go.microsoft.com/fwlink/?linkid=2131148. For more guidance on storing connection strings, see https://go.microsoft.com/fwlink/?LinkId=723263.
//        => optionsBuilder.UseSqlServer("Server=DESKTOP-4ACS5F5;Database=PostCodeDB4;Trusted_Connection=True;Encrypt=false;");

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
#warning To protect potentially sensitive information in your connection string, you should move it out of source code. You can avoid scaffolding the connection string by using the Name= syntax to read it from configuration - see https://go.microsoft.com/fwlink/?linkid=2131148. For more guidance on storing connection strings, see https://go.microsoft.com/fwlink/?LinkId=723263.
    => optionsBuilder.UseSqlServer("Server=DESKTOP-4ACS5F5;Database=PostCodeDB4;Trusted_Connection=True;Encrypt=false;");

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.UseCollation("Arabic_100_CI_AI_SC_UTF8");

        modelBuilder.Entity<AspNetRole>(entity =>
        {
            entity.Property(e => e.Id).UseCollation("SQL_Latin1_General_CP1_CI_AS");
            entity.Property(e => e.ConcurrencyStamp).UseCollation("SQL_Latin1_General_CP1_CI_AS");
            entity.Property(e => e.Name)
                .HasMaxLength(256)
                .UseCollation("SQL_Latin1_General_CP1_CI_AS");
            entity.Property(e => e.NormalizedName)
                .HasMaxLength(256)
                .UseCollation("SQL_Latin1_General_CP1_CI_AS");
        });

        modelBuilder.Entity<AspNetRoleClaim>(entity =>
        {
            entity.HasIndex(e => e.RoleId, "IX_AspNetRoleClaims_RoleId");

            entity.Property(e => e.ClaimType).UseCollation("SQL_Latin1_General_CP1_CI_AS");
            entity.Property(e => e.ClaimValue).UseCollation("SQL_Latin1_General_CP1_CI_AS");
            entity.Property(e => e.RoleId).UseCollation("SQL_Latin1_General_CP1_CI_AS");

            entity.HasOne(d => d.Role).WithMany(p => p.AspNetRoleClaims).HasForeignKey(d => d.RoleId);
        });

        modelBuilder.Entity<AspNetUser>(entity =>
        {
            entity.HasIndex(e => e.NormalizedEmail, "EmailIndex");

            entity.Property(e => e.Id).UseCollation("SQL_Latin1_General_CP1_CI_AS");
            entity.Property(e => e.ConcurrencyStamp).UseCollation("SQL_Latin1_General_CP1_CI_AS");
            entity.Property(e => e.Email)
                .HasMaxLength(256)
                .UseCollation("SQL_Latin1_General_CP1_CI_AS");
            entity.Property(e => e.NormalizedEmail)
                .HasMaxLength(256)
                .UseCollation("SQL_Latin1_General_CP1_CI_AS");
            entity.Property(e => e.NormalizedUserName)
                .HasMaxLength(256)
                .UseCollation("SQL_Latin1_General_CP1_CI_AS");
            entity.Property(e => e.PasswordHash).UseCollation("SQL_Latin1_General_CP1_CI_AS");
            entity.Property(e => e.PhoneNumber).UseCollation("SQL_Latin1_General_CP1_CI_AS");
            entity.Property(e => e.SecurityStamp).UseCollation("SQL_Latin1_General_CP1_CI_AS");
            entity.Property(e => e.UserName)
                .HasMaxLength(256)
                .UseCollation("SQL_Latin1_General_CP1_CI_AS");

            entity.HasMany(d => d.Roles).WithMany(p => p.Users)
                .UsingEntity<Dictionary<string, object>>(
                    "AspNetUserRole",
                    r => r.HasOne<AspNetRole>().WithMany().HasForeignKey("RoleId"),
                    l => l.HasOne<AspNetUser>().WithMany().HasForeignKey("UserId"),
                    j =>
                    {
                        j.HasKey("UserId", "RoleId");
                        j.ToTable("AspNetUserRoles");
                        j.HasIndex(new[] { "RoleId" }, "IX_AspNetUserRoles_RoleId");
                        j.IndexerProperty<string>("UserId").UseCollation("SQL_Latin1_General_CP1_CI_AS");
                        j.IndexerProperty<string>("RoleId").UseCollation("SQL_Latin1_General_CP1_CI_AS");
                    });
        });

        modelBuilder.Entity<AspNetUserClaim>(entity =>
        {
            entity.HasIndex(e => e.UserId, "IX_AspNetUserClaims_UserId");

            entity.Property(e => e.ClaimType).UseCollation("SQL_Latin1_General_CP1_CI_AS");
            entity.Property(e => e.ClaimValue).UseCollation("SQL_Latin1_General_CP1_CI_AS");
            entity.Property(e => e.UserId).UseCollation("SQL_Latin1_General_CP1_CI_AS");

            entity.HasOne(d => d.User).WithMany(p => p.AspNetUserClaims).HasForeignKey(d => d.UserId);
        });

        modelBuilder.Entity<AspNetUserLogin>(entity =>
        {
            entity.HasKey(e => new { e.LoginProvider, e.ProviderKey });

            entity.HasIndex(e => e.UserId, "IX_AspNetUserLogins_UserId");

            entity.Property(e => e.LoginProvider).UseCollation("SQL_Latin1_General_CP1_CI_AS");
            entity.Property(e => e.ProviderKey).UseCollation("SQL_Latin1_General_CP1_CI_AS");
            entity.Property(e => e.ProviderDisplayName).UseCollation("SQL_Latin1_General_CP1_CI_AS");
            entity.Property(e => e.UserId).UseCollation("SQL_Latin1_General_CP1_CI_AS");

            entity.HasOne(d => d.User).WithMany(p => p.AspNetUserLogins).HasForeignKey(d => d.UserId);
        });

        modelBuilder.Entity<AspNetUserToken>(entity =>
        {
            entity.HasKey(e => new { e.UserId, e.LoginProvider, e.Name });

            entity.Property(e => e.UserId).UseCollation("SQL_Latin1_General_CP1_CI_AS");
            entity.Property(e => e.LoginProvider).UseCollation("SQL_Latin1_General_CP1_CI_AS");
            entity.Property(e => e.Name).UseCollation("SQL_Latin1_General_CP1_CI_AS");
            entity.Property(e => e.Value).UseCollation("SQL_Latin1_General_CP1_CI_AS");

            entity.HasOne(d => d.User).WithMany(p => p.AspNetUserTokens).HasForeignKey(d => d.UserId);
        });

        modelBuilder.Entity<BuildingCreatorMapping>(entity =>
        {
            entity.ToTable("BuildingCreatorMapping");

            entity.Property(e => e.BuildingId).HasMaxLength(50);
            entity.Property(e => e.CreatedAt).HasColumnType("datetime");
            entity.Property(e => e.UserId).HasMaxLength(50);
        });

        modelBuilder.Entity<Postal>(entity =>
        {
            entity.HasKey(e => e.Id).HasName("PK_'Postals5-1$'");

            entity.Property(e => e.District).HasMaxLength(50);
            entity.Property(e => e.Geom).HasColumnName("geom");
            entity.Property(e => e.Latitude)
                .HasMaxLength(50)
                .HasColumnName("latitude");
            entity.Property(e => e.Longitude)
                .HasMaxLength(50)
                .HasColumnName("longitude");
            entity.Property(e => e.Postal1)
                .HasMaxLength(50)
                .HasColumnName("postal");
            entity.Property(e => e.Town).HasMaxLength(50);
        });

        modelBuilder.Entity<Models.PostalCode>(entity =>
        {
            entity.Property(e => e.Id).ValueGeneratedNever();
            entity.Property(e => e.District).HasMaxLength(255);
            entity.Property(e => e.PostCode).HasColumnName("postCode");
            entity.Property(e => e.TownCovera).HasMaxLength(255);
            entity.Property(e => e.TownName).HasMaxLength(255);
        });

        modelBuilder.Entity<Zone>(entity =>
        {
            entity.Property(e => e.MunicipalityId).HasMaxLength(255);
            entity.Property(e => e.Zone1).HasColumnName("Zone");
        });

        OnModelCreatingPartial(modelBuilder);
    }

    partial void OnModelCreatingPartial(ModelBuilder modelBuilder);
}
