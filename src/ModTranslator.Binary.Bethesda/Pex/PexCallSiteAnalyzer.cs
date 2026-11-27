using ModTranslator.Binary.Bethesda.Config;
using ModTranslator.Binary.Bethesda.Esp;
using ModTranslator.Domain.Models;

namespace ModTranslator.Binary.Bethesda.Pex;

/// <summary>
/// Performs 3-tier call-site allowlist dataflow analysis across parsed Papyrus bytecode.
/// </summary>
public static class PexCallSiteAnalyzer
{
    #region Public Analysis & Extraction

    /// <summary>
    /// Reads and classifies every string-table entry in <paramref name="pexPath"/>.
    /// </summary>
    public static PexDocument AnalyzeFile(string pexPath, PexAllowlistRegistry allowlist)
    {
        (PexDocument doc, IReadOnlyList<PexFunctionInfo> funcs, HashSet<int> locked) = PexReader.ReadFile(pexPath);
        return AnalyzeParsed(doc, funcs, locked, allowlist);
    }

    /// <summary>
    /// Converts analyzed <see cref="PexDocument"/> strings into workbench <see cref="ExtractedTranslationUnit"/> rows.
    /// </summary>
    public static IReadOnlyList<ExtractedTranslationUnit> ToTranslationUnits(PexDocument doc)
    {
        List<ExtractedTranslationUnit> list = [];
        foreach (PexStringEntry entry in doc.AnalyzedStrings)
        {
            if (string.IsNullOrWhiteSpace(entry.Value) || entry.SafetyTier == PexSafetyTier.Tier3StructuralLocked)
                continue;

            string stableKey = $"PEX|{doc.FileName}|{entry.Index}";
            list.Add(new ExtractedTranslationUnit(
                stableKey,
                $"PEX:{doc.FileName}",
                "PEX_",
                doc.SourceScriptName,
                entry.SafetyTier == PexSafetyTier.Tier1UiSafe ? "UI_LITERAL" : "LITERAL",
                entry.Index,
                StringTableKind.Pex,
                null,
                entry.Index,
                entry.SafetyTier,
                entry.Value,
                EspUnitExtractor.ComputeSha256(entry.Value),
                null,
                null,
                null,
                null,
                entry.CallSiteContext));
        }

        return list;
    }

    #endregion

    #region Dataflow Classification

    internal static PexDocument AnalyzeParsed(
        PexDocument rawDoc,
        IReadOnlyList<PexFunctionInfo> functions,
        HashSet<int> structuralLocked,
        PexAllowlistRegistry allowlist)
    {
        HashSet<int> uiSafe = [];
        Dictionary<int, string> contexts = new();

        foreach (PexFunctionInfo fn in functions)
        {
            foreach (PexInstruction insn in fn.Instructions)
                ClassifyInstruction(insn, fn, rawDoc.RawStringTable, allowlist, structuralLocked, uiSafe, contexts);
        }

        LockLikelyPaths(rawDoc.RawStringTable, structuralLocked);

        List<PexStringEntry> analyzed = new(rawDoc.RawStringTable.Count);
        for (int i = 0; i < rawDoc.RawStringTable.Count; i++)
        {
            PexSafetyTier tier = ResolveTier(i, structuralLocked, uiSafe);
            contexts.TryGetValue(i, out string? ctx);
            analyzed.Add(new PexStringEntry(i, rawDoc.RawStringTable[i], tier, ctx));
        }

        return new PexDocument
        {
            FileName = rawDoc.FileName,
            Sha256Hex = rawDoc.Sha256Hex,
            IsBigEndian = rawDoc.IsBigEndian,
            GameId = rawDoc.GameId,
            SourceScriptName = rawDoc.SourceScriptName,
            StringTableOffset = rawDoc.StringTableOffset,
            PostStringTableOffset = rawDoc.PostStringTableOffset,
            RawBytes = rawDoc.RawBytes,
            RawStringTable = rawDoc.RawStringTable,
            AnalyzedStrings = analyzed
        };
    }

    private static void ClassifyInstruction(
        PexInstruction insn,
        PexFunctionInfo fn,
        IReadOnlyList<string> strings,
        PexAllowlistRegistry allowlist,
        HashSet<int> locked,
        HashSet<int> uiSafe,
        Dictionary<int, string> contexts)
    {
        if (insn.OpCode is >= 0x0F and <= 0x13) // Comparison opcodes
        {
            LockAllLiterals(insn.Operands, locked);
            return;
        }

        if (insn.OpCode == 0x21 && insn.Operands.Count >= 3) // ArraySetElement
        {
            ClassifyArraySet(insn, fn, strings, allowlist, uiSafe, contexts);
            return;
        }

        if (insn.OpCode is 0x17 or 0x18 or 0x19) // Method calls
        {
            ClassifyMethodCall(insn, fn, strings, allowlist, locked, uiSafe, contexts);
        }
    }

    private static void ClassifyArraySet(
        PexInstruction insn,
        PexFunctionInfo fn,
        IReadOnlyList<string> strings,
        PexAllowlistRegistry allowlist,
        HashSet<int> uiSafe,
        Dictionary<int, string> contexts)
    {
        PexOperand targetArray = insn.Operands[0];
        PexOperand assignedValue = insn.Operands[2];
        if (targetArray.Kind == 1 && assignedValue.Kind == 2 &&
            allowlist.IsTier1ArrayTarget(strings[targetArray.StringIndex]))
        {
            uiSafe.Add(assignedValue.StringIndex);
            contexts.TryAdd(assignedValue.StringIndex, $"{fn.FunctionName}() -> {strings[targetArray.StringIndex]}[]");
        }
    }

    private static void ClassifyMethodCall(
        PexInstruction insn,
        PexFunctionInfo fn,
        IReadOnlyList<string> strings,
        PexAllowlistRegistry allowlist,
        HashSet<int> locked,
        HashSet<int> uiSafe,
        Dictionary<int, string> contexts)
    {
        (int methodOpIdx, int firstVarArgIdx) = insn.OpCode switch
        {
            0x17 => (0, 4), // CallMethod(name, obj, dest, count, ...args)
            0x18 => (0, 3), // CallParent(name, dest, count, ...args)
            _ => (1, 4)     // CallStatic(class, name, dest, count, ...args)
        };

        if (methodOpIdx >= insn.Operands.Count)
            return;

        string methodName = strings[insn.Operands[methodOpIdx].StringIndex];
        if (allowlist.IsTier3StructuralCall(methodName))
        {
            LockAllLiterals(insn.Operands.Skip(firstVarArgIdx), locked);
            return;
        }

        if (!allowlist.TryGetTier1Call(methodName, out PexAllowlistRegistry.Tier1CallRule? rule))
            return;

        ApplyTier1Rule(insn, fn, methodName, firstVarArgIdx, rule, locked, uiSafe, contexts);
    }

    private static void ApplyTier1Rule(
        PexInstruction insn,
        PexFunctionInfo fn,
        string methodName,
        int firstVarArgIdx,
        PexAllowlistRegistry.Tier1CallRule rule,
        HashSet<int> locked,
        HashSet<int> uiSafe,
        Dictionary<int, string> contexts)
    {
        for (int argIdx = 0; firstVarArgIdx + argIdx < insn.Operands.Count; argIdx++)
        {
            PexOperand operand = insn.Operands[firstVarArgIdx + argIdx];
            if (operand.Kind != 2)
                continue;

            if (rule.LockedArgs.Contains(argIdx))
                locked.Add(operand.StringIndex);
            else if (rule.UiArgs.Contains(argIdx))
            {
                uiSafe.Add(operand.StringIndex);
                contexts.TryAdd(operand.StringIndex, $"{fn.StateName}.{fn.FunctionName}() -> {methodName}(arg{argIdx})");
            }
        }
    }

    private static void LockAllLiterals(IEnumerable<PexOperand> operands, HashSet<int> locked)
    {
        foreach (PexOperand op in operands)
        {
            if (op.Kind == 2)
                locked.Add(op.StringIndex);
        }
    }

    private static void LockLikelyPaths(IReadOnlyList<string> strings, HashSet<int> locked)
    {
        for (int i = 0; i < strings.Count; i++)
        {
            string s = strings[i];
            if (s.Contains('\\') || s.EndsWith(".dds", StringComparison.OrdinalIgnoreCase) ||
                s.EndsWith(".nif", StringComparison.OrdinalIgnoreCase) || s.EndsWith(".bik", StringComparison.OrdinalIgnoreCase))
            {
                locked.Add(i);
            }
        }
    }

    private static PexSafetyTier ResolveTier(int index, HashSet<int> locked, HashSet<int> uiSafe)
    {
        if (locked.Contains(index))
            return PexSafetyTier.Tier3StructuralLocked;
        if (uiSafe.Contains(index))
            return PexSafetyTier.Tier1UiSafe;
        return PexSafetyTier.Tier2ReviewGated;
    }

    #endregion
}
