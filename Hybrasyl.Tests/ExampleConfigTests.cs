// This file is part of Project Hybrasyl.
//
// This program is free software; you can redistribute it and/or modify
// it under the terms of the Affero General Public License as published by
// the Free Software Foundation, version 3.
//
// This program is distributed in the hope that it will be useful, but
// without ANY WARRANTY; without even the implied warranty of MERCHANTABILITY
// or FITNESS FOR A PARTICULAR PURPOSE. See the Affero General Public License
// for more details.
//
// You should have received a copy of the Affero General Public License along
// with this program. If not, see <http://www.gnu.org/licenses/>.
//
// (C) 2020-2026 ERISCO, LLC
//
// For contributors and individual authors please refer to CONTRIBUTORS.MD.

using Hybrasyl.Xml.Objects;
using System.IO;
using System.Runtime.CompilerServices;
using Xunit;

namespace Hybrasyl.Tests;

public class ExampleConfigTests
{
    /// <summary>docker-compose mounts this file, so a file that does not load stops the server of each new owner.</summary>
    [Fact]
    public void ContribConfig_Loads()
    {
        var loaded = ServerConfig.LoadFromFile(RepoFile("contrib", "config.xml"), out var config, out var exception);

        Assert.Null(exception);
        Assert.True(loaded);
        Assert.Equal(2610, config.Network.Lobby.Port);
    }

    private static string RepoFile(string folder, string name, [CallerFilePath] string here = "")
        => Path.Combine(Path.GetDirectoryName(here)!, "..", folder, name);
}
