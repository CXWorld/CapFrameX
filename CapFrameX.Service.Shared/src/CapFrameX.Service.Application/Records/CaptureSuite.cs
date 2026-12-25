using CapFrameX.Service.Data;
using CapFrameX.Service.Data.Models;

namespace CapFrameX.Service.Application.Records;

/// <summary>The suite of the captures nobody has put into another one: those of this service, and those found in the capture folder.</summary>
public static class CaptureSuite
{
    /// <summary>Its name.</summary>
    public const string Name = "Captures";

    /// <summary>Its identity, fixed rather than generated so that a rebuilt index does not leave a second one behind.</summary>
    public static readonly Guid Id = new("b6f0f5c0-6a58-4a2f-9c3d-0a7f1c2e4d10");

    /// <summary>Its identity, once it is there: made in the context where it is not, and stored with whatever else that holds.</summary>
    /// <param name="context">The service database.</param>
    /// <param name="cancellationToken">Cancels the lookup.</param>
    public static async Task<Guid> IdAsync(CapFrameXDbContext context, CancellationToken cancellationToken)
    {
        if (await context.Suites.FindAsync([Id], cancellationToken) is null)
        {
            var now = DateTime.UtcNow;

            context.Suites.Add(new Suite
            {
                Id = Id,
                Name = Name,
                Description = "Captures of this PC, and those found in the capture folder.",
                Type = SuiteType.Miscellaneous,
                CreatedAt = now,
                UpdatedAt = now,
            });
        }

        return Id;
    }
}
