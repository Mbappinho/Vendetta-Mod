using System;
using System.IO;
using Vendetta.Core.Data;

namespace Vendetta.Core.Tests;

/// <summary>Access to the repository's data folder, copied next to the test assembly.</summary>
internal static class TestData
{
    public static string Directory => Path.Combine(AppContext.BaseDirectory, "data");

    public static string Read(string fileName) => File.ReadAllText(Path.Combine(Directory, fileName));

    private static readonly Lazy<GameData> Cached = new Lazy<GameData>(() => DataLoader.LoadFromDirectory(Directory));

    /// <summary>The repository data, loaded once. Tests must not modify it.</summary>
    public static GameData Load() => Cached.Value;
}
