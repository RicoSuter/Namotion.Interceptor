# AGENTS.md

Rules for working on HomeBlaze, in addition to the [AGENTS.md](../../AGENTS.md) of the repository. The full description is in [Project Structure](HomeBlaze/Data/Files/Docs/architecture/project-structure.md) and [Versioning and Compatibility](HomeBlaze/Data/Files/Docs/architecture/design/versioning.md). Read them before adding a project, a reference between projects or a public type that plugins use.

## Projects

- `HomeBlaze.<Area>` holds logic without UI, `.Abstractions` the contracts, `.Components` the UI and `.Components.Shared` UI that plugins may reuse.
- `Namotion.Devices.<Name>` holds the subjects of a device, has no UI and works without HomeBlaze. `Namotion.Devices.<Name>.HomeBlaze` holds only its UI.
- Device libraries and other plugins reference only `*.Abstractions` and `*.Components.Shared` projects of HomeBlaze. Everything else is internal.

## API for plugins

- A `.Components.Shared` library may use internal projects, but no internal type appears in its public API and the project reference has `PrivateAssets="compile"`.
- When a plugin or device library needs something internal, propose to move it into an abstractions or shared library, or to improve the API there. Do not work around it with a copy, a shim or a reference to the internal project.
- Breaking changes are fine after the maintainer agreed. Take more care in `*.Abstractions` and `*.Components.Shared`, as plugins are compiled against them: [Abstractions Layering](HomeBlaze/Data/Files/Docs/architecture/design/versioning.md#abstractions-layering-implemented) says how such an API grows without breaking them. Review the diff of the API snapshot, and list each break with its migration step in the pull request.
