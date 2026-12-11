
var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddProblemDetails();

var app = builder.Build();

app.UseExceptionHandler();

app.MapControllers();

app.MapGet("/", () => Results.Ok(new
{
    product = "AxonDrive",
    description = "Connected Vehicle Intelligence Platform",
    version = "0.1.0"
}));

app.MapGet("/health", () => Results.Ok(new
{
    status = "healthy",
    service = "AxonDrive.API",
    timestamp = DateTimeOffset.UtcNow
}));

app.Run();
