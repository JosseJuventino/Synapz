using Microsoft.Extensions.Hosting;
using Synapz.Bot.Infrastructure;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddBotServices();

var host = builder.Build();

await host.RunAsync();