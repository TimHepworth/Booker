CREATE OR ALTER PROCEDURE dbo.KB_SP_OutboxEvent_ListPending
    @AfterOutboxEventId  BIGINT = 0,
    @MaxRows             INT = 100
AS
/*  Purpose : Unprocessed outbox events in order, for the background workers that send notifications (Phase 12).
    Tenancy : System job across businesses; each row carries its TenantId.
    Result  : OutboxEventId, TenantId, EventType, AggregateType, AggregateId, PayloadJson, CreatedUtc.
*/
BEGIN
    SET NOCOUNT ON;

    SELECT TOP (@MaxRows) OutboxEventId, TenantId, EventType, AggregateType, AggregateId, PayloadJson, CreatedUtc
      FROM dbo.KB_OutboxEvents
     WHERE ProcessedUtc IS NULL AND OutboxEventId > @AfterOutboxEventId
     ORDER BY OutboxEventId;
END
