using System.CommandLine;
using CrmGuys.Dataverse.Cli;

using var services = CliServices.Build(CliSettings.FromProcess());
return await CliApp.RunAsync(args, services, new InvocationConfiguration());
