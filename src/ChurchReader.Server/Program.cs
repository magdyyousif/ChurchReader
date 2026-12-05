var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSignalR();

var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/api/health", () => Results.Ok(new
{
    status = "healthy",
    service = "ChurchReader.Server",
    utcNow = DateTime.UtcNow
}));

app.MapFallbackToFile("index.html");

app.Run();

public partial class Program;
