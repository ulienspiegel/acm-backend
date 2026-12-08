using Acm.Api.Concerts;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
// Let status-code pages write Problem Details for binding failures in every environment.
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = false);
builder.Services.AddOptions<TicketmasterOptions>()
    .BindConfiguration("Ticketmaster")
    .Validate(options => !string.IsNullOrWhiteSpace(options.ApiKey),
        "Configure Ticketmaster:ApiKey before starting the API.")
    .ValidateOnStart();

builder.Services.AddHttpClient<TicketmasterClient>(client =>
    {
        client.BaseAddress = new Uri("https://app.ticketmaster.com/discovery/v2/");
        client.Timeout = TimeSpan.FromSeconds(5);
        client.MaxResponseContentBufferSize = 8 * 1024 * 1024;
    })
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false })
    .RemoveAllLoggers();
builder.Services.AddSingleton<TicketmasterRequestGate>();
builder.Services.AddScoped<IConcertSearch, ConcertSearch>();

var app = builder.Build();
app.UseExceptionHandler();
app.UseStatusCodePages();
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapConcerts();
app.Run();

/// <summary>API entry point for integration tests.</summary>
public partial class Program { }
