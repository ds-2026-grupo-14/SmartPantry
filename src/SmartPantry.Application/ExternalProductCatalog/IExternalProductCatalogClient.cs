using System.Threading;
using System.Threading.Tasks;
using Volo.Abp.Application.Dtos;

namespace SmartPantry.ExternalProductCatalog;

public interface IExternalProductCatalogClient
{
    Task<ExternalProductDto?> GetByBarcodeAsync(
        string barcode,
        CancellationToken cancellationToken = default);

    Task<PagedResultDto<ExternalProductDto>> SearchByTextAsync(
        string query,
        int skipCount,
        int maxResultCount,
        CancellationToken cancellationToken = default);
}
