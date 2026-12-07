using System;
using System.Collections.Generic;

namespace AbpDemo.Promotions;

public readonly record struct EngineGiftKey(Guid BreakId, int? LineIdx);
public sealed record EngineGiftOption(Guid Id, Guid ProductId, Guid UomId, decimal Quantity, decimal Available, bool CanSelect);
public sealed record EngineGiftGroup(EngineGiftKey Key, Guid ProgramId, string Program, string Tier, bool ChooseOne,
    bool Pending, IReadOnlyList<EngineGiftOption> Options, IReadOnlyList<Guid> Selected);
public sealed record EngineSuggestion(Guid ProgramId, string Program, Guid ProductId, Guid UomId, int? LineIdx,
    decimal Quantity, EngineAward Award, bool ChooseOne);
