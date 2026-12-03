using System;
using System.Threading.Tasks;
using Volo.Abp.DependencyInjection;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Guids;
using Volo.Abp.Uow;

namespace SmartPantry.ExternalProductCatalog;

public class ExternalApiCallLogger : IExternalApiCallLogger, ITransientDependency
{
    private readonly IRepository<ExternalApiCallLog, Guid> _logRepository;
    private readonly IUnitOfWorkManager _unitOfWorkManager;
    private readonly IGuidGenerator _guidGenerator;

    public ExternalApiCallLogger(
        IRepository<ExternalApiCallLog, Guid> logRepository,
        IUnitOfWorkManager unitOfWorkManager,
        IGuidGenerator guidGenerator)
    {
        _logRepository = logRepository;
        _unitOfWorkManager = unitOfWorkManager;
        _guidGenerator = guidGenerator;
    }

    public async Task LogCallAsync(
        string operationType,
        string outcomeStatus,
        int? httpStatusCode,
        int durationMs,
        int queryTermLength)
    {
        var log = new ExternalApiCallLog(
            _guidGenerator.Create(),
            operationType,
            outcomeStatus,
            httpStatusCode,
            durationMs,
            queryTermLength);

        using var uow = _unitOfWorkManager.Begin(requiresNew: true, isTransactional: true);
        await _logRepository.InsertAsync(log, autoSave: true);
        await uow.CompleteAsync();
    }
}
