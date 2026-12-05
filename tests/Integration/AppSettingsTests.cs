using Cockpit.Domain;
using Cockpit.Application;
using Cockpit.Infrastructure.Persistence;
using Xunit;
namespace Cockpit.Integration;
public sealed class AppSettingsTests : IDisposable
{
    [Fact] public void CsvRowLimitDefaultsPersistsAndRejectsInvalidUpdates()
    {
        var store = new AppSettingsStore(FilePath, 700);
        Assert.Equal(100_000, store.Read().CsvMaxRows);
        var saved = store.Save(store.Read() with { CsvMaxRows = 500_000 }, false);
        Assert.Equal(500_000, new AppSettingsStore(FilePath, 700).Read().CsvMaxRows);
        saved = store.Save(saved with { CsvMaxRows = 100_000_000 }, false);
        Assert.Equal(100_000_000, store.Read().CsvMaxRows);
        foreach (var invalid in new[] { -1, 0, 999, 100_000_001, int.MaxValue })
            Assert.Equal("invalid_csv_max_rows", Assert.Throws<CommandRejected>(() => store.Save(saved with { CsvMaxRows = invalid }, false)).Code);
        Assert.Equal(saved, store.Read());
    }
    [Fact] public void SamplingIntervalDefaultsToConfigurationAndPersistsWithoutResettingOtherSettings()
    {
        var store = new AppSettingsStore(FilePath, 700);
        Assert.Null(store.Read().SampleSeconds);
        var saved = store.Save(store.Read() with { SampleSeconds = 60 }, false);
        Assert.Equal(60, new AppSettingsStore(FilePath, 700).Read().SampleSeconds);
        foreach (var invalid in new[] { 0, 4, 7, 301 })
        {
            var error = Assert.Throws<CommandRejected>(() => store.Save(saved with { SampleSeconds = invalid }, false));
            Assert.Equal("invalid_sample_seconds", error.Code);
        }
        Assert.Equal(saved, store.Read());
        var renamed = store.Save(saved with { PlantName = "New name" }, false);
        Assert.Equal(60, renamed.SampleSeconds);
        Assert.Equal(0, renamed.PowerGeneration);
    }
    [Fact] public void PlantModelSurvivesRestartAndRejectsInvalidOrConflictingUpdates()
    {
        var store = new AppSettingsStore(FilePath, 700);
        var options = new PlantModelOptions { Zones = 2, Zone1 = "radiator", Buffer = true };
        var saved = store.Save(store.Read() with { PlantModel = options }, false);
        Assert.Equal(options, new AppSettingsStore(FilePath, 700).Read().PlantModel);
        Assert.Equal(0, saved.PowerGeneration);
        Assert.Throws<CommandRejected>(() => store.Save(saved with { PlantModel = options with { Zones = 6 } }, false));
        Assert.Throws<CommandRejected>(() => store.Save(saved with { PlantModel = options with { Zone1 = "anything" } }, false));
        Assert.Throws<CommandRejected>(() => store.Save(saved with { PlantModel = options with { Speed = double.NaN } }, false));
        Assert.Throws<CommandRejected>(() => store.Save(saved with { Revision = 0 }, false));
        Assert.Equal(saved, store.Read());
    }
    [Fact] public void HouseTemperaturePersistsAndOnlySourceChangesAdvanceGeneration()
    {
        var store = new AppSettingsStore(FilePath, 700);
        Assert.False(store.Read().PlantModel.HouseTemperature.Enabled);
        var defaults = store.Save(store.Read() with { PlantModel = new() { HouseTemperature = new(false, new()) } }, false);
        Assert.Equal(0, defaults.HouseTemperatureGeneration);
        var sensor = new HouseTemperatureOptions(true, new("house/sensor", "$.temperature"));
        var saved = store.Save(store.Read() with { PlantModel = new() { HouseTemperature = sensor } }, false);
        Assert.Equal(1, saved.HouseTemperatureGeneration);
        Assert.Equal(sensor, new AppSettingsStore(FilePath, 700).Read().PlantModel.HouseTemperature);
        var visual = store.Save(saved with { PlantModel = saved.PlantModel with { Buffer = true } }, false);
        Assert.Equal(1, visual.HouseTemperatureGeneration); Assert.Equal(0, visual.PowerGeneration);
        Assert.Throws<CommandRejected>(() => store.Save(visual with { PlantModel = visual.PlantModel with { HouseTemperature = sensor with { Input = new("house/#", "") } } }, false));
        Assert.Throws<CommandRejected>(() => store.Save(visual with { PlantModel = visual.PlantModel with { HouseTemperature = sensor with { Input = new("house", "$..x") } } }, false));
        var disabled = store.Save(visual with { PlantModel = visual.PlantModel with { HouseTemperature = sensor with { Enabled = false } } }, false);
        Assert.Equal(2, disabled.HouseTemperatureGeneration);
    }
    [Fact] public void HouseTargetTemperaturePersistsWithIndependentGeneration()
    {
        var store = new AppSettingsStore(FilePath, 700);
        Assert.False(store.Read().PlantModel.HouseTargetTemperature.Enabled);
        var sensor = new HouseTemperatureOptions(true, new("house", "$.target"));
        var saved = store.Save(store.Read() with { PlantModel = new() { HouseTargetTemperature = sensor } }, false);
        Assert.Equal(1, saved.HouseTargetTemperatureGeneration);
        Assert.Equal(0, saved.HouseTemperatureGeneration);
        Assert.Equal(sensor, new AppSettingsStore(FilePath, 700).Read().PlantModel.HouseTargetTemperature);
        var actual = store.Save(saved with { PlantModel = saved.PlantModel with { HouseTemperature = sensor } }, false);
        Assert.Equal(1, actual.HouseTargetTemperatureGeneration);
        Assert.Equal(1, actual.HouseTemperatureGeneration);
        var disabled = store.Save(actual with { PlantModel = actual.PlantModel with { HouseTargetTemperature = sensor with { Enabled = false } } }, false);
        Assert.Equal(2, disabled.HouseTargetTemperatureGeneration);
        Assert.Equal(1, disabled.HouseTemperatureGeneration);
        Assert.Throws<CommandRejected>(() => store.Save(disabled with { PlantModel = disabled.PlantModel with { HouseTargetTemperature = sensor with { Input = new("house/#", "") } } }, false));
        Assert.Throws<CommandRejected>(() => store.Save(disabled with { PlantModel = disabled.PlantModel with { HouseTargetTemperature = sensor with { Input = new("house", "$..x") } } }, false));
    }
    [Fact] public void DailyCompletenessDefaultsToTwentyHoursAndPersistsIndependently()
    {
        var store = new AppSettingsStore(FilePath, 700);
        Assert.Equal(20, store.Read().DailyCompletenessHours);
        var saved = store.Save(store.Read() with { DailyCompletenessHours = 18.5 }, false);
        Assert.Equal(18.5, new AppSettingsStore(FilePath, 700).Read().DailyCompletenessHours);
        Assert.Equal(0, saved.PowerGeneration); Assert.Equal(0, saved.HouseTemperatureGeneration);
        foreach (var invalid in new[] { 0d, 24.5, double.NaN, double.PositiveInfinity })
            Assert.Throws<CommandRejected>(() => store.Save(saved with { DailyCompletenessHours = invalid }, false));
        Assert.Equal(saved, store.Read());
    }
    private readonly string directory = Path.Combine(Path.GetTempPath(), "cockpit-settings-" + Guid.NewGuid());
    private string FilePath => Path.Combine(directory, "settings.json");
    public void Dispose() { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    [Fact] public void RelaySwitchingDefaultsOffAndSurvivesRestart()
    {
        var store = new AppSettingsStore(FilePath, 700);
        Assert.False(store.Read().EnableRelaySwitching);
        store.Save(store.Read() with { EnableRelaySwitching = true }, false);
        Assert.True(new AppSettingsStore(FilePath, 700).Read().EnableRelaySwitching);
    }
    [Fact] public void AlternativeSettingsSurviveRestartAndOnlyPowerChangesAdvanceGeneration()
    {
        var store = new AppSettingsStore(FilePath, 700);
        var power = new AlternativePowerOptions(true, new("meter", "$.power"), new("heater", ""));
        var saved = store.Save(new("House", 700) { AlternativePower = power }, false);
        Assert.Equal(1, saved.PowerGeneration);
        Assert.Equal(power, new AppSettingsStore(FilePath, 700).Read().AlternativePower);
        var renamed = store.Save(saved with { PlantName = "Renamed" }, false);
        Assert.Equal(1, renamed.PowerGeneration);
        var disabled = store.Save(renamed with { AlternativePower = power with { Enabled = false } }, false);
        Assert.Equal(2, disabled.PowerGeneration);
        Assert.Equal(power.Heatpump, disabled.AlternativePower.Heatpump);
        Assert.Throws<CommandRejected>(() => store.Save(disabled with { AlternativePower = power with { Heatpump = new("meter/#", "$.power") } }, false));
        Assert.Equal(disabled, store.Read());
    }
    [Fact] public void SavesAndReloadsWithoutChangingDefaultsBeforeSave()
    {
        var store = new AppSettingsStore(FilePath, 700);
        Assert.Equal(700, store.Read().RetentionDays);
        var saved = store.Save(new(" Haus ", 600, 0), true);
        Assert.Equal("Haus", saved.PlantName);
        Assert.Equal(1, saved.Revision);
        Assert.Equal(saved, new AppSettingsStore(FilePath, 700).Read());
    }
    [Fact] public void RejectsLostUpdatesAndUnconfirmedDeletion()
    {
        var store = new AppSettingsStore(FilePath, 700);
        Assert.Equal("retention_confirmation_required", Assert.Throws<CommandRejected>(() => store.Save(new("Haus", 699), false)).Code);
        Assert.False(File.Exists(FilePath));
        store.Save(new("Haus", 700), false);
        Assert.Equal("settings_conflict", Assert.Throws<CommandRejected>(() => store.Save(new("Andere", 700), false)).Code);
        Assert.Equal("Haus", new AppSettingsStore(FilePath, 700).Read().PlantName);
    }
    [Theory][InlineData("",700)][InlineData("Haus\nName",700)][InlineData("Haus",0)][InlineData("Haus",701)]
    public void InvalidInputPreservesState(string name,int days)
    {
        var store = new AppSettingsStore(FilePath, 700);
        Assert.Throws<CommandRejected>(() => store.Save(new(name, days), true));
        Assert.Equal(0, store.Read().Revision);
    }
    [Fact] public void FailedWriteDoesNotChangeActiveValue()
    {
        Directory.CreateDirectory(directory);
        var store = new AppSettingsStore(FilePath, 700);
        Directory.CreateDirectory(FilePath);
        Assert.Throws<CommandRejected>(() => store.Save(new("Haus", 700), false));
        Assert.Equal(0, store.Read().Revision);
    }
}
