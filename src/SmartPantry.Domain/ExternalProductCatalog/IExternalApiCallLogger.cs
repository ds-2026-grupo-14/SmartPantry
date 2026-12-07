using System.Threading.Tasks;

namespace SmartPantry.ExternalProductCatalog;

public interface IExternalApiCallLogger
{
    Task LogCallAsync(
        string operationType,
        string outcomeStatus,
        int? httpStatusCode,
        int durationMs,
        int queryTermLength);
}
