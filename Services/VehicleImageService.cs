using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using FleetIQ.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.FileProviders;

namespace FleetIQ.Services;

public class VehicleImageService(IWebHostEnvironment environment)
{
    private const string DefaultVehicleImagePath = "/images/vehicles/default-vehicle.svg";

    public string GetVehicleImagePath(Vehicle? vehicle)
    {
        if (vehicle is null)
        {
            return DefaultVehicleImagePath;
        }

        foreach (var candidate in BuildCandidates(vehicle))
        {
            if (FileExists(candidate))
            {
                return candidate;
            }
        }

        return FileExists(DefaultVehicleImagePath) ? DefaultVehicleImagePath : DefaultVehicleImagePath;
    }

    private IEnumerable<string> BuildCandidates(Vehicle vehicle)
    {
        var customPhotoPath = NormalizePath(vehicle.CustomPhotoPath);
        if (!string.IsNullOrWhiteSpace(customPhotoPath))
        {
            yield return customPhotoPath;
        }

        var color = NormalizeSegment(vehicle.Color);
        var make = NormalizeSegment(vehicle.Make);
        var model = NormalizeSegment(vehicle.Model);
        var bodyType = vehicle.BodyType.HasValue ? NormalizeSegment(vehicle.BodyType.Value.ToString()) : string.Empty;

        if (!string.IsNullOrWhiteSpace(color) && !string.IsNullOrWhiteSpace(make) && !string.IsNullOrWhiteSpace(model))
        {
            yield return $"/images/vehicles/generated/{color}-{make}-{model}.svg";
        }

        if (!string.IsNullOrWhiteSpace(make) && !string.IsNullOrWhiteSpace(model))
        {
            yield return $"/images/vehicles/models/{make}-{model}.svg";
        }

        if (!string.IsNullOrWhiteSpace(bodyType))
        {
            yield return $"/images/vehicles/body-types/{bodyType}.svg";
        }
    }

    private bool FileExists(string path)
    {
        var relativePath = path.Trim().TrimStart('~').TrimStart('/');
        return environment.WebRootFileProvider.GetFileInfo(relativePath).Exists;
    }

    private static string NormalizePath(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var normalized = value.Trim().TrimStart('~').Trim();
        if (!normalized.StartsWith('/'))
        {
            normalized = "/" + normalized;
        }

        return normalized;
    }

    private static string NormalizeSegment(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var normalized = value.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(normalized.Length);
        var previousHyphen = false;

        foreach (var ch in normalized)
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (category == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            if (char.IsLetterOrDigit(ch))
            {
                builder.Append(ch);
                previousHyphen = false;
                continue;
            }

            if (char.IsWhiteSpace(ch) || ch is '-' or '_' or '/')
            {
                if (!previousHyphen && builder.Length > 0)
                {
                    builder.Append('-');
                    previousHyphen = true;
                }
            }
        }

        var result = builder.ToString().Trim('-');
        return Regex.Replace(result, "-+", "-");
    }
}