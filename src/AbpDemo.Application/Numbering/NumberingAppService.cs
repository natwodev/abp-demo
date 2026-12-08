using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AbpDemo.Catalog;
using AbpDemo.Permissions;
using Microsoft.AspNetCore.Authorization;
using Volo.Abp;
using Volo.Abp.Application.Dtos;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Uow;

namespace AbpDemo.Numbering;

[Authorize(AbpDemoPermissions.Numberings.Default)]
public class NumberingAppService : CatalogAppService, INumberingAppService
{
    public virtual async Task<PagedResultDto<NumberingDto>> GetListAsync(CatalogListInput input)
    {
        var query = await Repository<NumberingSequence>().GetQueryableAsync();
        if (!string.IsNullOrWhiteSpace(input.Search))
        {
            var search = input.Search.Trim().ToUpperInvariant();
            query = query.Where(x => x.Code.ToUpper().Contains(search) || x.Name.ToUpper().Contains(search));
        }
        var count = await AsyncExecuter.LongCountAsync(query);
        var rows = await AsyncExecuter.ToListAsync(query.OrderBy(x => x.Code).Skip(input.SkipCount).Take(input.MaxResultCount));
        var ids = rows.Select(x => x.Id).ToArray();
        var counters = (await Repository<NumberingCounter>().GetListAsync(x => ids.Contains(x.NumberingSequenceId)))
            .ToLookup(x => x.NumberingSequenceId);
        var sample = await SampleDistributorAsync();
        return new(count, rows.Select(x => Map(x, counters[x.Id], sample)).ToList());
    }

    public virtual async Task<NumberingStateDto> GetStateAsync(Guid id)
    {
        var sample = await SampleDistributorAsync();
        var counters = await Repository<NumberingCounter>().GetListAsync(x => x.NumberingSequenceId == id);
        var names = (await Repository<Company>().GetListAsync()).ToDictionary(x => x.Id.ToString("N"), x => x.Code + " · " + x.Name);
        return new(Today, sample?.Id ?? Guid.Empty, sample?.Code ?? "",
            counters.OrderByDescending(x => x.PeriodKey).ThenBy(x => names.GetValueOrDefault(x.ScopeKey))
                .Select(x => new NumberingCounterDto(x.ScopeKey, names.GetValueOrDefault(x.ScopeKey), x.PeriodKey, x.LastNumber))
                .ToList());
    }

    [Authorize(AbpDemoPermissions.Numberings.Create)]
    [UnitOfWork(true)]
    public virtual async Task<NumberingDto> CreateAsync(SaveNumberingDto input)
    {
        var item = new NumberingSequence(GuidGenerator.Create());
        await ApplyAsync(item, input);
        await Repository<NumberingSequence>().InsertAsync(item, autoSave: true);
        return Map(item, [], await SampleDistributorAsync());
    }

    [Authorize(AbpDemoPermissions.Numberings.Update)]
    [UnitOfWork(true)]
    public virtual async Task<NumberingDto> UpdateAsync(Guid id, SaveNumberingDto input)
    {
        var item = await Repository<NumberingSequence>().GetAsync(id);
        var code = item.Code;
        await ApplyAsync(item, input);
        // Loại đơn để trống ô bộ đánh số tìm bộ mặc định theo mã, nên mã này không được đổi.
        if (code == NumberingFormat.DefaultCode && item.Code != code)
            throw DefaultLocked();
        await Repository<NumberingSequence>().UpdateAsync(item, autoSave: true);
        var counters = await Repository<NumberingCounter>().GetListAsync(x => x.NumberingSequenceId == id);
        return Map(item, counters, await SampleDistributorAsync());
    }

    [Authorize(AbpDemoPermissions.Numberings.Delete)]
    [UnitOfWork(true)]
    public virtual async Task DeleteAsync(Guid id)
    {
        var item = await Repository<NumberingSequence>().GetAsync(id);
        if (item.Code == NumberingFormat.DefaultCode)
            throw DefaultLocked();
        // Đã cấp số hoặc loại đơn đang chọn thì chỉ được tắt.
        EnsureUnused(item.Name,
            (await Repository<NumberingCounter>().CountAsync(x => x.NumberingSequenceId == id), "NumberingUI:UsagePeriods"),
            (await Repository<OrderType>().CountAsync(x => x.NumberingSequenceId == id), "NumberingUI:UsageOrderTypes"));
        await Repository<NumberingSequence>().DeleteAsync(item, autoSave: true);
    }

    private static BusinessException DefaultLocked() =>
        new BusinessException(NumberingErrorCodes.DefaultLocked).WithData("Code", NumberingFormat.DefaultCode);

    private async Task ApplyAsync(NumberingSequence item, SaveNumberingDto input)
    {
        var (code, name) = Normalize(input.Code, input.Name, NumberingFormat.MaxNameLength);
        var id = item.Id;
        await EnsureCodeFreeAsync<NumberingSequence>(x => x.Id != id && x.Code.ToUpper() == code, code);
        var template = NumberingFormat.NormalizeTemplate(input.Template);
        if (!Enum.IsDefined(input.Reset))
            throw new BusinessException(NumberingErrorCodes.Fields);
        if (NumberingFormat.Validate(template, input.Digits, input.StartNumber, input.Step, input.WarningNumber,
                input.Reset, input.PerDistributor) is { } issue)
        {
            var exception = new BusinessException(issue.Code);
            if (issue.Value is not null)
                exception.WithData(issue.Key, issue.Value);
            throw exception;
        }

        item.Code = code;
        item.Name = name;
        item.Template = template;
        item.Digits = input.Digits;
        item.StartNumber = input.StartNumber;
        item.Step = input.Step;
        item.Reset = input.Reset;
        item.PerDistributor = input.PerDistributor;
        item.WarningNumber = input.WarningNumber;
        item.IsActive = input.IsActive;
    }

    private DateOnly Today => DateOnly.FromDateTime(Clock.Now);

    private async Task<Company?> SampleDistributorAsync() =>
        (await Repository<Company>().GetListAsync()).OrderBy(x => x.Code).FirstOrDefault();

    private NumberingDto Map(NumberingSequence x, IEnumerable<NumberingCounter> counters, Company? sample)
    {
        var scope = x.ScopeKey(sample?.Id ?? Guid.Empty);
        var period = NumberingFormat.PeriodKey(x.Reset, Today);
        var last = counters.FirstOrDefault(c => c.ScopeKey == scope && c.PeriodKey == period)?.LastNumber;
        var next = last is { } value ? value + x.Step : x.StartNumber;
        return new(x.Id, x.Code, x.Name, x.Template, x.Digits, x.StartNumber, x.Step, x.Reset, x.PerDistributor,
            x.WarningNumber, x.IsActive)
        {
            NextNumber = next <= x.MaxNumber ? x.Format(next, Today, sample?.Code ?? "") : null,
            NearlyExhausted = x.WarningNumber is { } warning && next >= warning,
            SampleDistributor = sample?.Code
        };
    }
}
