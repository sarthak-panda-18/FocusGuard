using System.Text.Json.Serialization;

namespace FocusGuard.Services;

/// <summary>
/// Compile-time System.Text.Json source generation context so Release builds with
/// PublishTrimmed=true serialize Session and legacy usage dictionaries without reflection.
/// </summary>
[JsonSerializable(typeof(Session))]
[JsonSerializable(typeof(Dictionary<string, double>))]
[JsonSerializable(typeof(RemoteVersionInfo))]
internal sealed partial class FocusGuardJsonContext : JsonSerializerContext
{
}
