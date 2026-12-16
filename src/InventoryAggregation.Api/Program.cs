using InventoryAggregation.Api.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddProblemDetails();
builder.Services.AddInventoryAggregation(builder.Configuration);
builder.Services.AddApiSecurity(builder.Configuration);
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwagger();

var app = builder.Build();

app.UseApiMiddleware();

#pragma warning disable S6966
app.Run();
#pragma warning restore S6966
