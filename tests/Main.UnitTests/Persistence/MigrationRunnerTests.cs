using Main.Infrastructure.Persistence;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace Main.UnitTests.Persistence;

public sealed class MigrationRunnerTests
{
    private static MigrationRunner CreateRunner(Mock<IDatabaseMigrator> migrator, bool apply) =>
        new(migrator.Object, Options.Create(new DatabaseOptions { ApplyMigrationsOnStartup = apply }), NullLogger<MigrationRunner>.Instance);

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Migrations")]
    public async Task RunAsync_AutomaticMigrationsEnabled_MigratesOnce()
    {
        var migrator = new Mock<IDatabaseMigrator>(MockBehavior.Strict);
        migrator.Setup(m => m.MigrateAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        var applied = await CreateRunner(migrator, apply: true).RunAsync(TestContext.Current.CancellationToken);

        applied.ShouldBeTrue();
        migrator.Verify(m => m.MigrateAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Migrations")]
    public async Task RunAsync_AutomaticMigrationsDisabled_NeverTouchesTheDatabase()
    {
        var migrator = new Mock<IDatabaseMigrator>(MockBehavior.Strict);

        var applied = await CreateRunner(migrator, apply: false).RunAsync(TestContext.Current.CancellationToken);

        applied.ShouldBeFalse();
        migrator.Verify(m => m.MigrateAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    [Trait("AC", "FEAT-005/NFR-Migrations")]
    public void DatabaseOptions_Default_DoesNotApplyMigrations()
    {
        new DatabaseOptions().ApplyMigrationsOnStartup.ShouldBeFalse();
    }
}
