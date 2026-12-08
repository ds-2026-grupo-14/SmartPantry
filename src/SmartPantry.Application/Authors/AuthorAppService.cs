using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Caching.Distributed;
using MiniExcelLibs;
using SmartPantry.Permissions;
using SmartPantry.Shared;
using Volo.Abp;
using Volo.Abp.Application.Dtos;
using Volo.Abp.Application.Services;
using Volo.Abp.Authorization;
using Volo.Abp.Caching;
using Volo.Abp.Content;
using Volo.Abp.Domain.Repositories;
using System.Linq.Dynamic.Core;

namespace SmartPantry.Authors;

[Authorize(SmartPantryPermissions.Authors.Default)]
public class AuthorAppService : ApplicationService, IAuthorAppService
{
    private readonly IRepository<Author, Guid> _repository;
    private readonly IDistributedCache<AuthorExcelDownloadTokenCacheItem, string> _excelDownloadTokenCache;

    public AuthorAppService(
        IRepository<Author, Guid> repository,
        IDistributedCache<AuthorExcelDownloadTokenCacheItem, string> excelDownloadTokenCache)
    {
        _repository = repository;
        _excelDownloadTokenCache = excelDownloadTokenCache;
    }

    public async Task<AuthorDto> GetAsync(Guid id)
    {
        var author = await _repository.GetAsync(id);
        return ObjectMapper.Map<Author, AuthorDto>(author);
    }

    public async Task<PagedResultDto<AuthorDto>> GetListAsync(PagedAndSortedResultRequestDto input)
    {
        var queryable = await _repository.GetQueryableAsync();
        var query = ApplySorting(queryable, input.Sorting)
            .Skip(input.SkipCount)
            .Take(input.MaxResultCount);

        var authors = await AsyncExecuter.ToListAsync(query);
        var totalCount = await AsyncExecuter.CountAsync(queryable);

        return new PagedResultDto<AuthorDto>(
            totalCount,
            ObjectMapper.Map<List<Author>, List<AuthorDto>>(authors)
        );
    }

    [Authorize(SmartPantryPermissions.Authors.Create)]
    public async Task<AuthorDto> CreateAsync(CreateUpdateAuthorDto input)
    {
        var author = ObjectMapper.Map<CreateUpdateAuthorDto, Author>(input);
        await _repository.InsertAsync(author);
        return ObjectMapper.Map<Author, AuthorDto>(author);
    }

    [Authorize(SmartPantryPermissions.Authors.Edit)]
    public async Task<AuthorDto> UpdateAsync(Guid id, CreateUpdateAuthorDto input)
    {
        var author = await _repository.GetAsync(id);
        ObjectMapper.Map(input, author);
        await _repository.UpdateAsync(author);
        return ObjectMapper.Map<Author, AuthorDto>(author);
    }

    [Authorize(SmartPantryPermissions.Authors.Delete)]
    public async Task DeleteAsync(Guid id)
    {
        await _repository.DeleteAsync(id);
    }

    [AllowAnonymous]
    public async Task<IRemoteStreamContent> GetListAsExcelFileAsync(AuthorExcelDownloadDto input)
    {
        if (string.IsNullOrWhiteSpace(input.DownloadToken))
        {
            throw new AbpAuthorizationException("Invalid download token.");
        }

        var downloadToken = await _excelDownloadTokenCache.GetAsync(input.DownloadToken);
        if (downloadToken == null || !string.Equals(input.DownloadToken, downloadToken.Token, StringComparison.Ordinal))
        {
            throw new AbpAuthorizationException("Invalid download token.");
        }

        await _excelDownloadTokenCache.RemoveAsync(input.DownloadToken);

        var queryable = await _repository.GetQueryableAsync();
        var query = ApplySorting(queryable, input.Sorting);
        var authors = await AsyncExecuter.ToListAsync(query);

        var memoryStream = new MemoryStream();
        await memoryStream.SaveAsAsync(ObjectMapper.Map<List<Author>, List<AuthorExcelDto>>(authors));
        memoryStream.Seek(0, SeekOrigin.Begin);

        return new RemoteStreamContent(
            memoryStream,
            "Authors.xlsx",
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
        );
    }

    private static IOrderedQueryable<Author> ApplySorting(IQueryable<Author> query, string? sorting)
    {
        if (!string.IsNullOrWhiteSpace(sorting))
        {
            var parts = sorting.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length is 1 or 2)
            {
                var direction = parts.Length == 2 ? parts[1].ToLowerInvariant() : "asc";
                if (direction is "asc" or "desc")
                {
                    var isDesc = direction == "desc";
                    var ordered = parts[0].ToLowerInvariant() switch
                    {
                        "name" => isDesc ? query.OrderByDescending(x => x.Name) : query.OrderBy(x => x.Name),
                        "birthdate" => isDesc ? query.OrderByDescending(x => x.BirthDate) : query.OrderBy(x => x.BirthDate),
                        "creationtime" => isDesc ? query.OrderByDescending(x => x.CreationTime) : query.OrderBy(x => x.CreationTime),
                        _ => null
                    };

                    if (ordered is not null)
                    {
                        return ordered;
                    }
                }
            }
        }

        return query.OrderBy(x => x.Name);
    }

    public async Task<DownloadTokenResultDto> GetDownloadTokenAsync()
    {
        var token = GuidGenerator.Create().ToString("N");

        await _excelDownloadTokenCache.SetAsync(
            token,
            new AuthorExcelDownloadTokenCacheItem { Token = token },
            new DistributedCacheEntryOptions
            {
                AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(30)
            });

        return new DownloadTokenResultDto
        {
            Token = token
        };
    }
}
