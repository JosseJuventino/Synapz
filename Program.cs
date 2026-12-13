using Microsoft.Extensions.Hosting;
using Synapz.Bot.Infrastructure;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddBotServices(builder.Configuration);

var host = builder.Build();

await host.RunAsync();
