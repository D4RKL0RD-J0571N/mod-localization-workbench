using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace ModTranslator.Binary.Bethesda.Pex;

/// <summary>
/// Clean-room UESP-spec reader for compiled Papyrus <c>.PEX</c> scripts (Skyrim SE big-endian &amp; FO4+ little-endian).
/// </summary>
public sealed class PexReader
{
    private static readonly int[] FixedOperandCounts =
    [
        0, 3, 3, 3, 3, 3, 3, 3, 3, 3, 2, 2, 2, 2, 2, 3, 3, 3, 3, 3,
        1, 2, 2, 4, 3, 4, 1, 3, 3, 3, 2, 2, 3, 3, 4, 4, 3, 1, 3, 3,
        5, 5, 3, 3, 1, 3, 1, 6, 1, 1, 2
    ];

    #region Public Read API

    /// <summary>
    /// Reads a <c>.PEX</c> file from disk into a raw-slice-backed <see cref="PexDocument"/>.
    /// </summary>
    internal static (PexDocument Document, IReadOnlyList<PexFunctionInfo> Functions, HashSet<int> StructuralLockedIndices) ReadFile(string path) =>
        ReadBytes(File.ReadAllBytes(path), Path.GetFileName(path));

    /// <summary>
    /// Parses <c>.PEX</c> bytes, capturing exact String Table offsets and all structural/instruction references.
    /// </summary>
    internal static (PexDocument Document, IReadOnlyList<PexFunctionInfo> Functions, HashSet<int> StructuralLockedIndices) ReadBytes(
        byte[] bytes,
        string fileName)
    {
        if (bytes.Length < 16)
            throw new InvalidDataException($"File too small to be a PEX binary: {fileName}");

        bool bigEndian = DetectBigEndian(bytes);
        int pos = 6; // magic(4) + major(1) + minor(1)
        ushort gameId = ReadU16(bytes, ref pos, bigEndian);
        pos += 8; // compileTime(u64)

        string sourceScript = ReadWString(bytes, ref pos, bigEndian);
        _ = ReadWString(bytes, ref pos, bigEndian); // user
        _ = ReadWString(bytes, ref pos, bigEndian); // machine

        int strTableOffset = pos;
        List<string> strings = ReadStringTable(bytes, ref pos, bigEndian);
        int postStrOffset = pos;

        HashSet<int> locked = [];
        List<PexFunctionInfo> functions = [];

        ParseDebugSection(bytes, ref pos, bigEndian, gameId, locked);
        ParseUserFlags(bytes, ref pos, bigEndian, locked);
        ParseObjects(bytes, ref pos, bigEndian, gameId, strings, locked, functions);

        PexDocument doc = new()
        {
            FileName = fileName,
            Sha256Hex = Convert.ToHexStringLower(SHA256.HashData(bytes)),
            IsBigEndian = bigEndian,
            GameId = gameId,
            SourceScriptName = sourceScript,
            StringTableOffset = strTableOffset,
            PostStringTableOffset = postStrOffset,
            RawBytes = bytes,
            RawStringTable = strings
        };

        return (doc, functions, locked);
    }

    #endregion

    #region Header & Section Parsers

    private static bool DetectBigEndian(byte[] bytes)
    {
        if (bytes[0] == 0xFA && bytes[1] == 0x57 && bytes[2] == 0xC0 && bytes[3] == 0xDE)
            return true;
        if (bytes[0] == 0xDE && bytes[1] == 0xC0 && bytes[2] == 0x57 && bytes[3] == 0xFA)
            return false;

        throw new InvalidDataException("Invalid PEX magic header.");
    }

    private static List<string> ReadStringTable(byte[] bytes, ref int pos, bool bigEndian)
    {
        ushort count = ReadU16(bytes, ref pos, bigEndian);
        List<string> list = new(count);
        for (int i = 0; i < count; i++)
            list.Add(ReadWString(bytes, ref pos, bigEndian));

        return list;
    }

    private static void ParseDebugSection(byte[] bytes, ref int pos, bool bigEndian, ushort gameId, HashSet<int> locked)
    {
        byte hasDebug = bytes[pos++];
        if (hasDebug == 0)
            return;

        pos += 8; // modTime
        ushort funcCount = ReadU16(bytes, ref pos, bigEndian);
        for (int i = 0; i < funcCount; i++)
        {
            locked.Add(ReadU16(bytes, ref pos, bigEndian));
            locked.Add(ReadU16(bytes, ref pos, bigEndian));
            locked.Add(ReadU16(bytes, ref pos, bigEndian));
            pos += 1; // functionType
            ushort lineCount = ReadU16(bytes, ref pos, bigEndian);
            pos += lineCount * 2;
        }

        if (gameId >= 2)
        {
            SkipDebugExtended(bytes, ref pos, bigEndian, locked);
        }
    }

    private static void SkipDebugExtended(byte[] bytes, ref int pos, bool bigEndian, HashSet<int> locked)
    {
        ushort groupCount = ReadU16(bytes, ref pos, bigEndian);
        for (int i = 0; i < groupCount; i++)
        {
            locked.Add(ReadU16(bytes, ref pos, bigEndian));
            locked.Add(ReadU16(bytes, ref pos, bigEndian));
            locked.Add(ReadU16(bytes, ref pos, bigEndian));
            pos += 4;
            ushort propCount = ReadU16(bytes, ref pos, bigEndian);
            pos += propCount * 2;
        }

        ushort structCount = ReadU16(bytes, ref pos, bigEndian);
        for (int i = 0; i < structCount; i++)
        {
            locked.Add(ReadU16(bytes, ref pos, bigEndian));
            locked.Add(ReadU16(bytes, ref pos, bigEndian));
            ushort memCount = ReadU16(bytes, ref pos, bigEndian);
            pos += memCount * 2;
        }
    }

    private static void ParseUserFlags(byte[] bytes, ref int pos, bool bigEndian, HashSet<int> locked)
    {
        ushort count = ReadU16(bytes, ref pos, bigEndian);
        for (int i = 0; i < count; i++)
        {
            locked.Add(ReadU16(bytes, ref pos, bigEndian));
            pos += 1;
        }
    }

    private static void ParseObjects(
        byte[] bytes,
        ref int pos,
        bool bigEndian,
        ushort gameId,
        List<string> strings,
        HashSet<int> locked,
        List<PexFunctionInfo> functions)
    {
        ushort objCount = ReadU16(bytes, ref pos, bigEndian);
        for (int i = 0; i < objCount; i++)
        {
            ushort objNameIdx = ReadU16(bytes, ref pos, bigEndian);
            locked.Add(objNameIdx);
            uint size = ReadU32(bytes, ref pos, bigEndian);
            int objEnd = checked(pos + (int)size - 4);
            string objName = strings[objNameIdx];

            locked.Add(ReadU16(bytes, ref pos, bigEndian)); // parent
            locked.Add(ReadU16(bytes, ref pos, bigEndian)); // docString
            if (!bigEndian) pos += 1; // isConst
            pos += 4; // userFlags
            locked.Add(ReadU16(bytes, ref pos, bigEndian)); // autoStateName

            if (!bigEndian) SkipStructs(bytes, ref pos, bigEndian, locked);
            SkipVariables(bytes, ref pos, bigEndian, bigEndian ? false : true, locked);
            if (gameId >= 4) SkipGuards(bytes, ref pos, bigEndian, locked);
            ParseProperties(bytes, ref pos, bigEndian, objName, strings, locked, functions);
            ParseStates(bytes, ref pos, bigEndian, objName, strings, locked, functions);

            pos = objEnd;
        }
    }

    #endregion

    #region Object Member & Instruction Walkers

    private static void SkipStructs(byte[] bytes, ref int pos, bool bigEndian, HashSet<int> locked)
    {
        ushort count = ReadU16(bytes, ref pos, bigEndian);
        for (int i = 0; i < count; i++)
        {
            locked.Add(ReadU16(bytes, ref pos, bigEndian));
            ushort memCount = ReadU16(bytes, ref pos, bigEndian);
            for (int m = 0; m < memCount; m++)
            {
                locked.Add(ReadU16(bytes, ref pos, bigEndian));
                locked.Add(ReadU16(bytes, ref pos, bigEndian));
                pos += 4;
                _ = ReadOperand(bytes, ref pos, bigEndian, locked);
                pos += 1;
                locked.Add(ReadU16(bytes, ref pos, bigEndian));
            }
        }
    }

    private static void SkipVariables(byte[] bytes, ref int pos, bool bigEndian, bool hasConstFlag, HashSet<int> locked)
    {
        ushort count = ReadU16(bytes, ref pos, bigEndian);
        for (int i = 0; i < count; i++)
        {
            locked.Add(ReadU16(bytes, ref pos, bigEndian)); // name
            locked.Add(ReadU16(bytes, ref pos, bigEndian)); // type
            pos += 4; // userFlags
            _ = ReadOperand(bytes, ref pos, bigEndian, locked); // default value
            if (hasConstFlag) pos += 1;
        }
    }

    private static void SkipGuards(byte[] bytes, ref int pos, bool bigEndian, HashSet<int> locked)
    {
        ushort count = ReadU16(bytes, ref pos, bigEndian);
        for (int i = 0; i < count; i++)
            locked.Add(ReadU16(bytes, ref pos, bigEndian));
    }

    private static void ParseProperties(
        byte[] bytes,
        ref int pos,
        bool bigEndian,
        string objName,
        List<string> strings,
        HashSet<int> locked,
        List<PexFunctionInfo> functions)
    {
        ushort count = ReadU16(bytes, ref pos, bigEndian);
        for (int i = 0; i < count; i++)
        {
            ushort nameIdx = ReadU16(bytes, ref pos, bigEndian);
            locked.Add(nameIdx);
            locked.Add(ReadU16(bytes, ref pos, bigEndian)); // type
            locked.Add(ReadU16(bytes, ref pos, bigEndian)); // doc
            pos += 4; // userFlags
            byte flags = bytes[pos++];
            if ((flags & 4) != 0) locked.Add(ReadU16(bytes, ref pos, bigEndian));
            if ((flags & 5) == 1) functions.Add(ParseFunction(bytes, ref pos, bigEndian, objName, "", $"get_{strings[nameIdx]}", strings, locked));
            if ((flags & 6) == 2) functions.Add(ParseFunction(bytes, ref pos, bigEndian, objName, "", $"set_{strings[nameIdx]}", strings, locked));
        }
    }

    private static void ParseStates(
        byte[] bytes,
        ref int pos,
        bool bigEndian,
        string objName,
        List<string> strings,
        HashSet<int> locked,
        List<PexFunctionInfo> functions)
    {
        ushort stateCount = ReadU16(bytes, ref pos, bigEndian);
        for (int s = 0; s < stateCount; s++)
        {
            ushort stateIdx = ReadU16(bytes, ref pos, bigEndian);
            locked.Add(stateIdx);
            string stateName = strings[stateIdx];
            ushort funcCount = ReadU16(bytes, ref pos, bigEndian);
            for (int f = 0; f < funcCount; f++)
            {
                ushort fnIdx = ReadU16(bytes, ref pos, bigEndian);
                locked.Add(fnIdx);
                functions.Add(ParseFunction(bytes, ref pos, bigEndian, objName, stateName, strings[fnIdx], strings, locked));
            }
        }
    }

    private static PexFunctionInfo ParseFunction(
        byte[] bytes,
        ref int pos,
        bool bigEndian,
        string objName,
        string stateName,
        string fnName,
        List<string> strings,
        HashSet<int> locked)
    {
        locked.Add(ReadU16(bytes, ref pos, bigEndian)); // returnType
        locked.Add(ReadU16(bytes, ref pos, bigEndian)); // docString
        pos += 5; // userFlags(4) + flags(1)

        SkipVarTypeList(bytes, ref pos, bigEndian, locked); // params
        SkipVarTypeList(bytes, ref pos, bigEndian, locked); // locals

        ushort insnCount = ReadU16(bytes, ref pos, bigEndian);
        List<PexInstruction> insns = new(insnCount);
        for (int i = 0; i < insnCount; i++)
            insns.Add(ParseInstruction(bytes, ref pos, bigEndian, locked));

        _ = strings;
        return new PexFunctionInfo(objName, stateName, fnName, insns);
    }

    private static void SkipVarTypeList(byte[] bytes, ref int pos, bool bigEndian, HashSet<int> locked)
    {
        ushort count = ReadU16(bytes, ref pos, bigEndian);
        for (int i = 0; i < count; i++)
        {
            locked.Add(ReadU16(bytes, ref pos, bigEndian));
            locked.Add(ReadU16(bytes, ref pos, bigEndian));
        }
    }

    private static PexInstruction ParseInstruction(byte[] bytes, ref int pos, bool bigEndian, HashSet<int> locked)
    {
        byte op = bytes[pos++];
        if (op >= FixedOperandCounts.Length)
            throw new InvalidDataException($"Unknown PEX opcode 0x{op:X2} at offset {pos - 1}.");

        int fixedCount = FixedOperandCounts[op];
        List<PexOperand> ops = new(fixedCount);
        int extraVarArgs = 0;

        for (int i = 0; i < fixedCount; i++)
        {
            (PexOperand operand, int intVal) = ReadOperandWithInt(bytes, ref pos, bigEndian, locked);
            ops.Add(operand);
            if (i == fixedCount - 1)
                extraVarArgs = intVal;
        }

        if (op is 0x17 or 0x18 or 0x19 && extraVarArgs > 0)
        {
            for (int e = 0; e < extraVarArgs; e++)
                ops.Add(ReadOperand(bytes, ref pos, bigEndian, locked));
        }

        return new PexInstruction(op, ops);
    }

    #endregion

    #region Primitive Readers

    private static PexOperand ReadOperand(byte[] bytes, ref int pos, bool bigEndian, HashSet<int> locked) =>
        ReadOperandWithInt(bytes, ref pos, bigEndian, locked).Operand;

    private static (PexOperand Operand, int IntValue) ReadOperandWithInt(byte[] bytes, ref int pos, bool bigEndian, HashSet<int> locked)
    {
        byte kind = bytes[pos++];
        switch (kind)
        {
            case 1: // Identifier
                ushort idIdx = ReadU16(bytes, ref pos, bigEndian);
                locked.Add(idIdx);
                return (new PexOperand(kind, idIdx), 0);
            case 2: // String literal
                ushort strIdx = ReadU16(bytes, ref pos, bigEndian);
                return (new PexOperand(kind, strIdx), 0);
            case 3: // Integer
                int iv = (int)ReadU32(bytes, ref pos, bigEndian);
                return (new PexOperand(kind, 0), iv);
            case 4: // Float
                pos += 4;
                return (new PexOperand(kind, 0), 0);
            case 5: // Bool
                pos += 1;
                return (new PexOperand(kind, 0), 0);
            default:
                return (new PexOperand(kind, 0), 0);
        }
    }

    private static string ReadWString(byte[] bytes, ref int pos, bool bigEndian)
    {
        ushort len = ReadU16(bytes, ref pos, bigEndian);
        string text = Encoding.UTF8.GetString(bytes, pos, len);
        pos += len;
        return text;
    }

    private static ushort ReadU16(byte[] bytes, ref int pos, bool bigEndian)
    {
        ushort val = bigEndian
            ? BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(pos, 2))
            : BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(pos, 2));
        pos += 2;
        return val;
    }

    private static uint ReadU32(byte[] bytes, ref int pos, bool bigEndian)
    {
        uint val = bigEndian
            ? BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(pos, 4))
            : BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(pos, 4));
        pos += 4;
        return val;
    }

    #endregion
}
