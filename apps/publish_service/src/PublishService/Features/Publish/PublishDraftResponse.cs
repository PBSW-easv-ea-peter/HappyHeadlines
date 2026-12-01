namespace PublishService.Features.Publish;

// Variant: "Async" (queued, 202) or "Sync" (stored, 201) - visible in the response for the demo.
public record PublishDraftResponse(Guid DraftId, Guid EventId, DateTime PublishDate, string Variant);
