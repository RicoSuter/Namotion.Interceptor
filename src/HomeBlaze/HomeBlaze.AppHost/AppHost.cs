using Microsoft.Extensions.Configuration;

var builder = DistributedApplication.CreateBuilder(args);

// A persistent container outlives the AppHost and is reused on the next start, so F5 does not wait for it every
// time. Switched on by both launch profiles; off by default.
var containerLifetime = builder.Configuration.GetValue("AppHost:PersistentContainers", false)
    ? ContainerLifetime.Persistent
    : ContainerLifetime.Session;

var seq = builder.AddSeq("seq")
    .WithDataVolume()
    .WithLifetime(containerLifetime);

// An optional matterjs-server for the Matter controller (AppHost:Matter). Host networking, which Matter needs for IPv6
// link-local addresses and mDNS, works on Linux only; set the controller's ServerUrl to ws://localhost:5580/ws.
if (builder.Configuration.GetValue("AppHost:Matter", false))
{
    builder.AddContainer("matter-server", "matter-js/matterjs-server", "1.6.1")
        .WithImageRegistry("ghcr.io")
        .WithImageSHA256("5591f9f65926ca4b13b34cfd9c9888cb9d9ee9f147fe0b04c8e025cbeeee0eb7")
        .WithContainerRuntimeArgs("--network=host")
        .WithEnvironment("LISTEN_ADDRESS", "127.0.0.1")
        .WithEnvironment("DEFAULT_FABRIC_LABEL", "HomeBlaze")
        .WithVolume("matter-data", "/data")
        .WithLifetime(containerLifetime);
}

builder.AddProject<Projects.HomeBlaze>("homeblaze")
    .WithReference(seq)
    .WithExternalHttpEndpoints()
    .WithHttpHealthCheck("/health");

builder.Build().Run();
