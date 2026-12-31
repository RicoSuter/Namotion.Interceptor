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
    builder.AddContainer("matter-server", "matter-js/matterjs-server", "1.6.2")
        .WithImageRegistry("ghcr.io")
        .WithImageSHA256("586a52ccca1f6818f852751c0df6668a5111fc25384bb24478a27b566b994dbb")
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
