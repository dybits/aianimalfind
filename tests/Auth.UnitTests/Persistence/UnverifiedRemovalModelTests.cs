using Auth.Infrastructure.Erasure;
using Auth.Infrastructure.Identity;
using Auth.Infrastructure.Persistence;
using Auth.Infrastructure.UnverifiedRemoval;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Auth.UnitTests.Persistence;

/// <summary>The columns and the table of the automatic removal (FEAT-040, ADR-0043), read without a database.</summary>
public sealed class UnverifiedRemovalModelTests : IDisposable
{
    private readonly AuthDbContext _context = new(
        new DbContextOptionsBuilder<AuthDbContext>().UseSqlServer("Server=tcp:db.example,1433;Database=auth").Options);

    private IModel DesignModel => _context.GetService<IDesignTimeModel>().Model;

    public void Dispose() => _context.Dispose();

    [Fact]
    [Trait("AC", "FEAT-040/US-5/S1")]
    public void Users_RemovalDueAt_IsANullableDateTimeOffset()
    {
        var property = DesignModel.FindEntityType(typeof(AppUser))!.FindProperty(nameof(AppUser.RemovalDueAt)).ShouldNotBeNull();

        property.IsNullable.ShouldBeTrue();
        property.ClrType.ShouldBe(typeof(DateTimeOffset?));
        property.GetColumnType().ShouldBe("datetimeoffset");
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S6")]
    public void Users_RemovalKept_IsABitNotNullDefaultFalse()
    {
        var property = DesignModel.FindEntityType(typeof(AppUser))!.FindProperty(nameof(AppUser.RemovalKept)).ShouldNotBeNull();

        property.IsNullable.ShouldBeFalse();
        property.GetColumnType().ShouldBe("bit");
        property.GetDefaultValue().ShouldBe(false);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-2/S1")]
    public void UserErasures_Origin_IsATinyintNotNullDefaultByPerson()
    {
        var property = DesignModel.FindEntityType(typeof(UserErasure))!.FindProperty(nameof(UserErasure.Origin)).ShouldNotBeNull();

        property.IsNullable.ShouldBeFalse();
        property.GetColumnType().ShouldBe("tinyint");
        ((byte)property.GetDefaultValue()!).ShouldBe((byte)0);
        ((byte)ErasureOrigin.ByPerson).ShouldBe((byte)0);
        ((byte)ErasureOrigin.Unverified).ShouldBe((byte)1);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-2/S1")]
    public void Pending_DefaultsToByPerson_AndCarriesTheOriginItIsGiven()
    {
        var now = DateTimeOffset.UnixEpoch;

        UserErasure.Pending(Guid.NewGuid(), now).Origin.ShouldBe(ErasureOrigin.ByPerson);
        UserErasure.Pending(Guid.NewGuid(), now, ErasureOrigin.Unverified).Origin.ShouldBe(ErasureOrigin.Unverified);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S8")]
    public void UnverifiedRemovalState_IsASingletonTableWithACheckAndOneSeedRow()
    {
        var entity = DesignModel.FindEntityType(typeof(UnverifiedRemovalState)).ShouldNotBeNull();

        entity.GetSchema().ShouldBe("auth");
        entity.GetTableName().ShouldBe("UnverifiedRemovalState");
        entity.FindPrimaryKey()!.GetName().ShouldBe("PK_UnverifiedRemovalState");
        entity.FindPrimaryKey()!.Properties.Select(p => p.Name).ShouldBe([nameof(UnverifiedRemovalState.Id)]);
        entity.FindProperty(nameof(UnverifiedRemovalState.Id))!.GetColumnType().ShouldBe("tinyint");
        entity.FindProperty(nameof(UnverifiedRemovalState.LastRunAt))!.IsNullable.ShouldBeTrue();
        entity.FindProperty(nameof(UnverifiedRemovalState.NextRunAt))!.IsNullable.ShouldBeTrue();
        var check = entity.GetCheckConstraints().ShouldHaveSingleItem();
        check.Name.ShouldBe("CK_UnverifiedRemovalState_Singleton");
        check.Sql.ShouldBe("[Id] = 1");
        entity.GetForeignKeys().ShouldBeEmpty();
        entity.GetIndexes().ShouldBeEmpty();
        var seed = entity.GetSeedData().ShouldHaveSingleItem();
        seed[nameof(UnverifiedRemovalState.Id)].ShouldBe((byte)1);
        seed[nameof(UnverifiedRemovalState.LastRunAt)].ShouldBeNull();
        seed[nameof(UnverifiedRemovalState.NextRunAt)].ShouldBeNull();
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-1/S5")]
    public void RemovalColumns_AreNeverWrittenBackByAnUpdate()
    {
        var user = DesignModel.FindEntityType(typeof(AppUser))!;

        user.FindProperty(nameof(AppUser.RemovalDueAt))!.GetAfterSaveBehavior().ShouldBe(PropertySaveBehavior.Ignore);
        user.FindProperty(nameof(AppUser.RemovalKept))!.GetAfterSaveBehavior().ShouldBe(PropertySaveBehavior.Ignore);
        user.FindProperty(nameof(AppUser.EmailConfirmed))!.GetAfterSaveBehavior().ShouldBe(PropertySaveBehavior.Save);
    }

    [Fact]
    [Trait("AC", "FEAT-040/US-6/S1")]
    public void TheRemovalCheckClient_LogsOnlyWarningsAndAbove_SoNoUrlWithAnIdIsWritten()
    {
        var file = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Services", "Auth", "Auth.Api", "appsettings.json"));
        using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(file));

        document.RootElement.GetProperty("Logging").GetProperty("LogLevel").GetProperty("System.Net.Http.HttpClient.IMainRemovalCheck").GetString().ShouldBe("Warning");
        document.RootElement.GetProperty("Logging").GetProperty("LogLevel").GetProperty("Default").GetString().ShouldBe("Information");
    }
}
