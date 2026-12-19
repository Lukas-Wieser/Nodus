# Contributing to Parametrus

Contributions are welcome: bug reports, ideas, nodes, fixes, documentation and example graphs.

## License and CLA

Parametrus is licensed under the [Mozilla Public License 2.0](LICENSE). Before a pull request can be merged, you need to
sign the [Contributor License Agreement](CLA.md) once. The CLA is a license, not a transfer of copyright: you keep
the copyright in your work and allow the maintainer to distribute it under the MPL-2.0 and under other license terms
(e.g. a later license change or a commercial edition).

Signing happens on GitHub: when you open your first pull request, the CLA check asks you to comment with
`I have read the CLA Document and I hereby sign the CLA`.

## Source files

Every new source file (`.cs`, `.py`) starts with this header (`//` for C#, `#` for Python):

```
// Copyright (c) 2026 Lukas Wieser
// SPDX-License-Identifier: MPL-2.0
//
// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
```

XAML files (`.axaml`) start with the same header as an XML comment (`<!-- … -->`).

Third-party code keeps its original header and license; name it and its license in the pull request. Only libraries
under permissive licenses (MIT, Apache-2.0, BSD) are accepted.

## Rules

- No code, names, icons or UI elements taken from Grasshopper/McNeel, Trimble/Tekla or other products. Product names
  are used only to describe compatibility.
- Tekla DLLs are never committed or redistributed.
- Customer files and graphs generated from them do not belong in the repository.
- Run the tests before opening a pull request: `dotnet test tests/Parametrus.Core.Tests`.
