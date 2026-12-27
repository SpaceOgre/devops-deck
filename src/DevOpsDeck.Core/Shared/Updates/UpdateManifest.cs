using System.Text.Json;
using System.Text.Json.Serialization;

namespace DevOpsDeck.App.Shared.Updates;

/// <summary>
/// The signed part of the update file, as <c>tools/release/make-update-file.ps1</c> writes it. A field this version does
/// not know is ignored, so one can be added; a change that an older app would misread raises <see cref="Format"/>.
/// </summary>
/// <param name="App">Always <see cref="UpdateReader.App"/>: what the key signed for something else is no update.</param>
/// <param name="Format">Always <see cref="UpdateReader.Format"/>.</param>
/// <param name="Version">The version, <c>1.2.0</c>.</param>
/// <param name="Files">One download per platform.</param>
/// <param name="New">What is new, one short text per line; empty when nobody wrote it.</param>
/// <param name="Phone">
/// The phone app's file (name, size, SHA-256), never one of <paramref name="Files"/>. Kept as it came, so that a form the
/// phone does not know is the phone's to refuse and never the desktop app's.
/// </param>
internal sealed record UpdateManifest(string App, int Format, string Version, IReadOnlyList<UpdateManifestFile> Files, IReadOnlyList<string> New, JsonElement? Phone = null);

/// <summary>The phone app's file: what <see cref="UpdateManifest.Phone"/> holds.</summary>
/// <param name="Name">The APK's file name.</param>
/// <param name="Size">Its size in bytes.</param>
/// <param name="Sha256">Its SHA-256, in lower case hexadecimal.</param>
internal sealed record UpdateManifestPhone(string Name, long Size, string Sha256);

/// <summary>One platform's download.</summary>
/// <param name="Platform">The platform's name, <c>win-x64</c>.</param>
/// <param name="Name">The zip's file name.</param>
/// <param name="Size">Its size in bytes.</param>
/// <param name="Sha256">Its SHA-256, in lower case hexadecimal.</param>
internal sealed record UpdateManifestFile(string Platform, string Name, long Size, string Sha256);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    AllowDuplicateProperties = false,
    RespectNullableAnnotations = true,
    RespectRequiredConstructorParameters = true)]
[JsonSerializable(typeof(UpdateManifest))]
[JsonSerializable(typeof(UpdateManifestPhone))]
internal sealed partial class UpdateManifestJsonContext : JsonSerializerContext;
