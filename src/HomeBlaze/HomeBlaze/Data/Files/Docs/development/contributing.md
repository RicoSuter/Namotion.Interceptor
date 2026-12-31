---
title: Working in a Fork
navTitle: Fork and Contribute
---

# Working in a Fork

This page describes how to build a device or another integration of your own in a fork of the repository, run it in your installation as a plugin, and then keep it in the fork, share it with others as a plugin or contribute it to HomeBlaze. The packages of HomeBlaze are not on nuget.org, so a plugin is built inside the repository.

## Set Up the Fork

Fork [Namotion.Interceptor](https://github.com/RicoSuter/Namotion.Interceptor) on GitHub, clone the fork and add the original repository as `upstream`:

```bash
git remote add upstream https://github.com/RicoSuter/Namotion.Interceptor.git
```

[Running from source](../administration/installation.md#from-source) describes how to start HomeBlaze with the development data folder.

## Build with an Agent

A coding agent finds the rules of the repository on its own: [AGENTS.md](https://github.com/RicoSuter/Namotion.Interceptor/blob/master/AGENTS.md) for everything and [src/HomeBlaze/AGENTS.md](https://github.com/RicoSuter/Namotion.Interceptor/blob/master/src/HomeBlaze/AGENTS.md) for the projects of HomeBlaze and the API for plugins.

- In Claude Code, `/create-homeblaze-library <name>` leads from the documentation of the device to the finished library with tests and a documentation page.
- Ask any other agent to follow `.claude/commands/create-homeblaze-library.md`, which is plain text.

Choose the name of the library before you start, because configuration files store the full names of its types. Use `Namotion.Devices.<Name>` for a library that you want to contribute, and a prefix of your own, such as `MyCompany.Devices.<Name>`, for one that you share yourself. Tell the agent when it is your own prefix.

The agent goes through the [feature checklist](building-subjects.md#feature-checklist) with you. Without an agent, start with [Building Custom Subjects](building-subjects.md) and the [example](building-subjects/example.md).

## Run It from Source

To develop and debug the library, register it in HomeBlaze, see the App registration line of the [checklist](building-subjects.md#project-and-registration), and [run HomeBlaze from source](../administration/installation.md#from-source). The registration can stay in the fork: your installation runs the published image, which does not contain the library, and loads it as a plugin. When it conflicts with a new version of HomeBlaze, keep the lines of both sides.

## Run It as a Plugin

Give the subject project and the UI project the same version, for example `<Version>1.0.0</Version>`, pack both and copy the packages into the feed folder of the installation. Then add only the UI package to the plugin provider, which brings the subject package with it. [Installing and Updating a Plugin](../architecture/design/plugins.md#installing-and-updating-a-plugin) describes the pack command, the feed folder, how to add the plugin and when a restart is needed.

Build from the commit that the installation runs, which the [Installation](../administration/updates.md) subject shows, or from an older one.

To check that the packages load before you install them, take out the registration and run HomeBlaze from source: pack into `src/HomeBlaze/HomeBlaze/Plugins`, which git ignores, and list the UI package in `src/HomeBlaze/HomeBlaze/Data/Files/Plugins.json`. A source build needs no `LibraryPackageVersion`. Raise the version each time you pack, or run `Clear Cache` and restart, because an unpacked version is not read again. Do not commit the change of `Plugins.json`.

## Keep It in the Fork

A library does not have to become a part of HomeBlaze. It can stay in the fork, whether only you use it or others install it as a plugin too. When you update the installation, update the plugin with it:

1. Fetch with `git fetch upstream --tags` and merge the tag of the release you install into the fork, or `upstream/master` when you install an edge build.
2. Build and run the tests. The compiler shows where the API for plugins changed, and the pull request of the change lists the migration step.
3. Raise the version, pack again and install the new packages together with the update.

An older plugin keeps working as long as the API it uses did not change. Otherwise HomeBlaze starts without it and shows the reason, see [Plugin Compatibility](../architecture/design/versioning.md#plugin-compatibility-implemented).

## Share It as a Plugin

To share the library without contributing it, give others the packages of both projects, or put them into a NuGet feed that they add to their plugin provider. They install it as described in [Installing and Updating a Plugin](../architecture/design/plugins.md#installing-and-updating-a-plugin).

- Build it from the oldest release of HomeBlaze that it should run on, and name that release. A plugin can fail to load on an older one.
- Raise the version for every change, because an installation does not read a version again that it has already unpacked.
- Remove everything that belongs to your installation, such as addresses, serial numbers, names and keys.

## Contribute It

An integration is welcome in HomeBlaze when:

- Others can use it: it is for a product that is sold or a service that is open to the public, and not for one home.
- It ran as a plugin with the real device or service for a few weeks.
- It uses the official API where one covers the need. With an unofficial API, the documentation page says so at the top and names what can break. It does not read the data from web pages.
- You intend to maintain it, because the maintainers of HomeBlaze often do not have the device and cannot test a fix.

An integration that does not fit can still be [shared as a plugin](#share-it-as-a-plugin). For fixes, features and changes of the API see [Contributing](https://github.com/RicoSuter/Namotion.Interceptor/blob/master/CONTRIBUTING.md).

Open an issue that names the device or service and the API it uses. After an OK:

1. Create a branch from `upstream/master` that contains only the library with its tests and its documentation page.
2. Include the [registration](#run-it-from-source) in HomeBlaze, and remove the version from the projects.
3. Remove everything that belongs to your installation, as for [sharing](#share-it-as-a-plugin), also from the test data.
4. Open a pull request and fill in its template. When the library needs a change in the API for plugins, propose it in the issue first.

Once a version with the library is released, remove the plugin from `Plugins.json` when you update to it. The configuration files of your devices keep working, because the names of the types stay the same.
