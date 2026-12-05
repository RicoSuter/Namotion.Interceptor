# Z-Wave Definitions

The data `Namotion.ZWave.Generator` generates `CommandClasses/Generated` and the device index from. The files are inputs of the generator, not of the library build; the generated device index `../DeviceDatabase/devices.json.gz` is embedded in the library.

| File | Source | Version | License |
|---|---|---|---|
| `zwave.xml` | [Z-Wave-Alliance/z-wave-tools-core](https://github.com/Z-Wave-Alliance/z-wave-tools-core) `XmlFiles/zwave.xml`, unmodified | 2.20.1, commit `f33dc487341d7f8534dc416da442a7b4b0098da1`, SHA-256 `5bc191e90956de37197ee3d46e03ecfbdb703da8e91f1f1fc3f923e2b4b2b5fe` | BSD-3-Clause |
| `Registries/*.json` | [zwave-js/zwave-js](https://github.com/zwave-js/zwave-js) `packages/core/src/registries` (Sensors, Scales, Meters, Notifications), converted by `Namotion.ZWave.Generator/Scripts/port-zwave-js-registries.mjs` | commit `473703662970725e75fcf8d6f2d226c48dc4f3ba` | MIT |
| `../DeviceDatabase/devices.json.gz` | [zwave-js/zwave-js](https://github.com/zwave-js/zwave-js) `packages/config/config/devices` and `manufacturers.json`, reduced to identity, metadata texts and comments by `Namotion.ZWave.Generator` | commit `473703662970725e75fcf8d6f2d226c48dc4f3ba` | MIT |

Quirks of `zwave.xml` are corrected in `Namotion.ZWave.Generator/overrides.json`, never in the file itself.

## Updating

1. Replace `zwave.xml` with the new upstream file and update the table above.
2. To update the tables, check out zwave-js at the new commit and run `node src/HomeBlaze/Namotion.ZWave.Generator/Scripts/port-zwave-js-registries.mjs <zwave-js>/packages/core/src/registries src/HomeBlaze/Namotion.ZWave/Definitions/Registries` (Node 22.6 or later).
3. To update the device index, check out zwave-js at the new commit (the `packages/config/config` folder suffices, for example with a sparse checkout) and add `--zwave-js-config <zwave-js>/packages/config/config --zwave-js-commit <commit>` to the command of the next step, with the full 40-character commit hash (`git -C <zwave-js> rev-parse HEAD`). Without both options the index is left as it is. Update the commit of the index in the table above. The JSON in the index is the same on every platform, but the gzip bytes may differ between .NET runtimes, so regenerating with another runtime can change `devices.json.gz` without changing its content; the drift test compares the JSON.
4. Regenerate with `dotnet run --project src/HomeBlaze/Namotion.ZWave.Generator -- src/HomeBlaze`, review the diff of `CommandClasses/Generated` and of the opaque command snapshot, and run the tests.

## Licenses

### zwave.xml (BSD-3-Clause)

SPDX-License-Identifier: BSD-3-Clause

SPDX-FileCopyrightText: Z-Wave Alliance <https://z-wavealliance.org>

Copyright (c) Z-Wave Alliance <https://z-wavealliance.org>.

Redistribution and use in source and binary forms, with or without modification, are permitted provided that the following conditions are met:

1. Redistributions of source code must retain the above copyright notice, this list of conditions and the following disclaimer.

2. Redistributions in binary form must reproduce the above copyright notice, this list of conditions and the following disclaimer in the documentation and/or other materials provided with the distribution.

3. Neither the name of the copyright holder nor the names of its contributors may be used to endorse or promote products derived from this software without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT HOLDER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.

### zwave-js (MIT)

This notice covers both the ported registries and the device index generated from the zwave-js device files.

MIT License

Copyright (c) 2018-2024 AlCalzone

Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
