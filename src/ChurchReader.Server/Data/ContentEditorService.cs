using System.Text.Json;
using ChurchReader.Server.Data.ImportExport;
using ChurchReader.Server.Data.Models;
using ChurchReader.Server.Data.Search;
using ChurchReader.Server.Hubs;
using Microsoft.Data.Sqlite;

namespace ChurchReader.Server.Data;

public sealed record EditableChunkDto(
    string Id,
    string SectionId,
    int CanonicalOrder,
    string? Label,
    string SpeakerRole,
    bool IsInaudible,
    bool IsSeasonal,
    string? LiturgicalRuleJson,
    string? CrossRefSectionId,
    IReadOnlyList<string> Columns,
    IReadOnlyList<ChunkBlock> Blocks,
    bool HasNextChunkInSection);

public sealed record UpdateChunkRequest(
    string? Label,
    string SpeakerRole,
    bool IsInaudible,
    bool IsSeasonal,
    string? LiturgicalRuleJson,
    string? CrossRefSectionId,
    IReadOnlyList<string> Columns,
    IReadOnlyList<ChunkBlock> Blocks,
    bool PushLiveIfActive = true);

public sealed record SplitChunkRequest(
    int SplitAtBlockIndex,
    string? NewChunkLabel = null);

public sealed record SplitChunkResult(
    EditableChunkDto FirstChunk,
    EditableChunkDto SecondChunk);

public sealed class ContentEditorService(
    ISqliteConnectionFactory connectionFactory,
    LibraryRepository libraryRepository,
    LiveStateRepository liveStateRepository,
    SearchRepository searchRepository,
    LiveBroadcastService broadcastService)
{
    public async Task<EditableChunkDto?> GetEditableChunkAsync(string chunkId, CancellationToken ct = default)
    {
        var chunk = await libraryRepository.GetChunkByIdAsync(chunkId, ct);
        if (chunk is null) return null;

        var siblings = await libraryRepository.GetChunksBySectionAsync(chunk.SectionId, ct);
        var idx = siblings.ToList().FindIndex(c => c.Id == chunk.Id);
        var hasNext = idx >= 0 && idx + 1 < siblings.Count;

        return ToEditableDto(chunk, hasNext);
    }

    public async Task<EditableChunkDto> UpdateChunkAsync(
        string chunkId,
        UpdateChunkRequest request,
        CancellationToken ct = default)
    {
        var existing = await libraryRepository.GetChunkByIdAsync(chunkId, ct)
                       ?? throw new KeyNotFoundException($"Chunk '{chunkId}' not found.");

        if (request.Blocks is null || request.Blocks.Count == 0)
        {
            throw new ArgumentException("A chunk must contain at least one block.");
        }

        var columns = request.Columns is { Count: > 0 } ? request.Columns : ["en"];
        var updated = existing with
        {
            Label = string.IsNullOrWhiteSpace(request.Label) ? null : request.Label.Trim(),
            SpeakerRole = string.IsNullOrWhiteSpace(request.SpeakerRole) ? "None" : request.SpeakerRole.Trim(),
            IsInaudible = request.IsInaudible,
            IsSeasonal = request.IsSeasonal,
            LiturgicalRuleJson = string.IsNullOrWhiteSpace(request.LiturgicalRuleJson) ? null : request.LiturgicalRuleJson.Trim(),
            CrossRefSectionId = string.IsNullOrWhiteSpace(request.CrossRefSectionId) ? null : request.CrossRefSectionId.Trim(),
            ColumnsJson = JsonSerializer.Serialize(columns, BookImportExportService.CanonicalJsonOptions),
            BlocksJson = JsonSerializer.Serialize(request.Blocks, BookImportExportService.CanonicalJsonOptions)
        };

        await libraryRepository.UpsertChunkAsync(updated, ct);

        if (request.PushLiveIfActive)
        {
            var live = await liveStateRepository.GetAsync(ct);
            if (string.Equals(live.ActiveChunkId, chunkId, StringComparison.Ordinal))
            {
                await liveStateRepository.UpdateAsync(s => s, ct);
                await broadcastService.BroadcastCurrentSnapshotAsync(ct);
            }
        }

        return (await GetEditableChunkAsync(chunkId, ct))!;
    }

    public async Task<SplitChunkResult> SplitChunkAsync(
        string chunkId,
        SplitChunkRequest request,
        CancellationToken ct = default)
    {
        var existing = await libraryRepository.GetChunkByIdAsync(chunkId, ct)
                       ?? throw new KeyNotFoundException($"Chunk '{chunkId}' not found.");

        var blocks = DeserializeList<ChunkBlock>(existing.BlocksJson);
        if (request.SplitAtBlockIndex <= 0 || request.SplitAtBlockIndex >= blocks.Count)
        {
            throw new ArgumentException($"Split index must be between 1 and {blocks.Count - 1}.");
        }

        var firstBlocks = blocks.Take(request.SplitAtBlockIndex).ToList();
        var secondBlocks = blocks.Skip(request.SplitAtBlockIndex).ToList();
        var newChunkId = $"{chunkId}-p{Guid.NewGuid():N}"[..Math.Min(40, chunkId.Length + 8)];

        var siblings = (await libraryRepository.GetChunksBySectionAsync(existing.SectionId, ct)).ToList();
        var insertAt = siblings.FindIndex(c => c.Id == chunkId) + 1;

        var firstChunk = existing with
        {
            BlocksJson = JsonSerializer.Serialize(firstBlocks, BookImportExportService.CanonicalJsonOptions)
        };

        var secondChunk = new ChunkRecord(
            Id: newChunkId,
            SectionId: existing.SectionId,
            CanonicalOrder: existing.CanonicalOrder + 5,
            Label: string.IsNullOrWhiteSpace(request.NewChunkLabel)
                ? (string.IsNullOrWhiteSpace(existing.Label) ? "Part 2" : $"{existing.Label} (Part 2)")
                : request.NewChunkLabel.Trim(),
            SpeakerRole: secondBlocks[0].Speaker ?? existing.SpeakerRole,
            IsInaudible: existing.IsInaudible,
            IsSeasonal: existing.IsSeasonal,
            LiturgicalRuleJson: existing.LiturgicalRuleJson,
            CrossRefSectionId: null,
            ColumnsJson: existing.ColumnsJson,
            BlocksJson: JsonSerializer.Serialize(secondBlocks, BookImportExportService.CanonicalJsonOptions));

        siblings[insertAt - 1] = firstChunk;
        siblings.Insert(insertAt, secondChunk);

        await using (var conn = connectionFactory.CreateConnection())
        await using (var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct))
        {
            await using (var ins = conn.CreateCommand())
            {
                ins.Transaction = tx;
                ins.CommandText = """
                    INSERT INTO Chunk (
                        Id, SectionId, CanonicalOrder, Label, SpeakerRole,
                        IsInaudible, IsSeasonal, LiturgicalRuleJson, CrossRefSectionId,
                        ColumnsJson, BlocksJson
                    ) VALUES (
                        $id, $secId, $ord, $label, $speaker,
                        $inaudible, $seasonal, $rule, $xref, $cols, $blocks
                    );
                    """;
                ins.Parameters.AddWithValue("$id", secondChunk.Id);
                ins.Parameters.AddWithValue("$secId", secondChunk.SectionId);
                ins.Parameters.AddWithValue("$ord", secondChunk.CanonicalOrder);
                ins.Parameters.AddWithValue("$label", (object?)secondChunk.Label ?? DBNull.Value);
                ins.Parameters.AddWithValue("$speaker", secondChunk.SpeakerRole);
                ins.Parameters.AddWithValue("$inaudible", secondChunk.IsInaudible ? 1 : 0);
                ins.Parameters.AddWithValue("$seasonal", secondChunk.IsSeasonal ? 1 : 0);
                ins.Parameters.AddWithValue("$rule", (object?)secondChunk.LiturgicalRuleJson ?? DBNull.Value);
                ins.Parameters.AddWithValue("$xref", DBNull.Value);
                ins.Parameters.AddWithValue("$cols", secondChunk.ColumnsJson);
                ins.Parameters.AddWithValue("$blocks", secondChunk.BlocksJson);
                await ins.ExecuteNonQueryAsync(ct);
            }

            await using (var updFirst = conn.CreateCommand())
            {
                updFirst.Transaction = tx;
                updFirst.CommandText = "UPDATE Chunk SET BlocksJson = $blocks WHERE Id = $id;";
                updFirst.Parameters.AddWithValue("$blocks", firstChunk.BlocksJson);
                updFirst.Parameters.AddWithValue("$id", firstChunk.Id);
                await updFirst.ExecuteNonQueryAsync(ct);
            }

            // Renormalize CanonicalOrder cleanly (10, 20, 30...) across section siblings
            for (var i = 0; i < siblings.Count; i++)
            {
                await using var ordCmd = conn.CreateCommand();
                ordCmd.Transaction = tx;
                ordCmd.CommandText = "UPDATE Chunk SET CanonicalOrder = $ord WHERE Id = $id;";
                ordCmd.Parameters.AddWithValue("$ord", (i + 1) * 10);
                ordCmd.Parameters.AddWithValue("$id", siblings[i].Id);
                await ordCmd.ExecuteNonQueryAsync(ct);
            }

            await tx.CommitAsync(ct);
        }

        await searchRepository.IndexChunkAsync(firstChunk.Id, ct);
        await searchRepository.IndexChunkAsync(secondChunk.Id, ct);

        var live = await liveStateRepository.GetAsync(ct);
        if (string.Equals(live.ActiveChunkId, chunkId, StringComparison.Ordinal))
        {
            await liveStateRepository.UpdateAsync(s => s, ct);
            await broadcastService.BroadcastCurrentSnapshotAsync(ct);
        }

        return new SplitChunkResult(
            (await GetEditableChunkAsync(firstChunk.Id, ct))!,
            (await GetEditableChunkAsync(secondChunk.Id, ct))!);
    }

    public async Task<EditableChunkDto> MergeWithNextChunkAsync(string chunkId, CancellationToken ct = default)
    {
        var existing = await libraryRepository.GetChunkByIdAsync(chunkId, ct)
                       ?? throw new KeyNotFoundException($"Chunk '{chunkId}' not found.");

        var siblings = (await libraryRepository.GetChunksBySectionAsync(existing.SectionId, ct)).ToList();
        var idx = siblings.FindIndex(c => c.Id == chunkId);
        if (idx < 0 || idx + 1 >= siblings.Count)
        {
            throw new InvalidOperationException("No following chunk in this section to merge with.");
        }

        var nextChunk = siblings[idx + 1];
        var mergedBlocks = new List<ChunkBlock>();
        mergedBlocks.AddRange(DeserializeList<ChunkBlock>(existing.BlocksJson));
        mergedBlocks.AddRange(DeserializeList<ChunkBlock>(nextChunk.BlocksJson));

        var mergedCols = DeserializeList<string>(existing.ColumnsJson)
            .Union(DeserializeList<string>(nextChunk.ColumnsJson), StringComparer.OrdinalIgnoreCase)
            .ToList();

        var live = await liveStateRepository.GetAsync(ct);
        var wasLiveAffected =
            string.Equals(live.ActiveChunkId, existing.Id, StringComparison.Ordinal) ||
            string.Equals(live.ActiveChunkId, nextChunk.Id, StringComparison.Ordinal);

        await using (var conn = connectionFactory.CreateConnection())
        await using (var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct))
        {
            if (string.Equals(live.ActiveChunkId, nextChunk.Id, StringComparison.Ordinal))
            {
                await using var moveLive = conn.CreateCommand();
                moveLive.Transaction = tx;
                moveLive.CommandText = "UPDATE LiveState SET ActiveChunkId = $id WHERE SingletonId = 1;";
                moveLive.Parameters.AddWithValue("$id", existing.Id);
                await moveLive.ExecuteNonQueryAsync(ct);
            }

            await using (var upd = conn.CreateCommand())
            {
                upd.Transaction = tx;
                upd.CommandText = "UPDATE Chunk SET ColumnsJson = $cols, BlocksJson = $blocks WHERE Id = $id;";
                upd.Parameters.AddWithValue("$cols", JsonSerializer.Serialize(mergedCols, BookImportExportService.CanonicalJsonOptions));
                upd.Parameters.AddWithValue("$blocks", JsonSerializer.Serialize(mergedBlocks, BookImportExportService.CanonicalJsonOptions));
                upd.Parameters.AddWithValue("$id", existing.Id);
                await upd.ExecuteNonQueryAsync(ct);
            }

            await using (var del = conn.CreateCommand())
            {
                del.Transaction = tx;
                del.CommandText = "DELETE FROM Chunk WHERE Id = $id;";
                del.Parameters.AddWithValue("$id", nextChunk.Id);
                await del.ExecuteNonQueryAsync(ct);
            }

            await tx.CommitAsync(ct);
        }

        await searchRepository.RemoveChunkAsync(nextChunk.Id, ct);
        await searchRepository.IndexChunkAsync(existing.Id, ct);

        if (wasLiveAffected)
        {
            await liveStateRepository.UpdateAsync(s => s, ct);
            await broadcastService.BroadcastCurrentSnapshotAsync(ct);
        }

        return (await GetEditableChunkAsync(existing.Id, ct))!;
    }

    private static EditableChunkDto ToEditableDto(ChunkRecord c, bool hasNext) => new(
        Id: c.Id,
        SectionId: c.SectionId,
        CanonicalOrder: c.CanonicalOrder,
        Label: c.Label,
        SpeakerRole: c.SpeakerRole,
        IsInaudible: c.IsInaudible,
        IsSeasonal: c.IsSeasonal,
        LiturgicalRuleJson: c.LiturgicalRuleJson,
        CrossRefSectionId: c.CrossRefSectionId,
        Columns: DeserializeList<string>(c.ColumnsJson),
        Blocks: DeserializeList<ChunkBlock>(c.BlocksJson),
        HasNextChunkInSection: hasNext);

    private static List<T> DeserializeList<T>(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        return JsonSerializer.Deserialize<List<T>>(json, BookImportExportService.CanonicalJsonOptions) ?? [];
    }
}
