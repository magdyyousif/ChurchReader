namespace ChurchReader.Server.Data;

public sealed class ChurchReaderOptions
{
    public const string SectionName = "ChurchReader";

    public string DatabasePath { get; set; } = "data/churchreader.db";
    public string AdminPin { get; set; } = "1234";
    public bool SeedOnStartup { get; set; } = false;
}
