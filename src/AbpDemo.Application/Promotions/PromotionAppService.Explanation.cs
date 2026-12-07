using System;
using System.Linq;
using System.Threading.Tasks;

namespace AbpDemo.Promotions;

public partial class PromotionAppService
{
    public virtual async Task<PromotionExplanationDto> ExplainAsync(SavePromotionDto input)
    {
        var refs = await LazyServiceProvider.LazyGetRequiredService<PromotionReferenceLoader>().LoadAsync(includeRules: true);
        return new(DescribeDraft(input, refs));
    }

    private string DescribeDraft(SavePromotionDto input, PromotionReferences refs)
    {
        var program = new PromotionProgram(Guid.NewGuid());
        PromotionMapping.Apply(input, program);
        var (breaks, gifts) = BuildDetails(program.Id, input);
        var offer = new EngineOffer(program, breaks, gifts, (input.ExcludedPromotionIds ?? []).ToHashSet());
        return LazyServiceProvider.LazyGetRequiredService<PromotionExplanation>().DescribeProgram(offer, input.RuleTreeJson, refs);
    }
}
