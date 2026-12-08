# 256 Foundation public donation feed

This is an optional Main-hosted dashboard projection, not part of consensus or
share admission. Only enable `enable_foundation_donation_feed` on the Bitcoin
mainnet node that receives telemetry for the public SV2 service. Leave it off
on appliance, private, development, and test networks.

Deploy a native SV2 pool version that sends `channelScopeVersion: 2`. Legacy
adapters still update the ordinary mining stats but are ignored by the
donation feed: local channel numbers alone are not unique across connections.
One hosted adapter instance is supported. Its existing adapter token stays
private; no changes to the miner's authorization or payout rule are required.

`GET /api/donations/v1/256foundation` is read-only with a 30-second cache.
Browser reads from `https://gridpool.net` require no credentials. The payout
projection describes the fixed Foundation address, while accepted-share
telemetry counts only the Main hosted SV2 endpoint. A public alias is
self-declared via `FOUNDATION_ADDRESS.donate-ALIAS`; the feed never publishes
ordinary worker labels, channel IDs, or metadata for anonymous miners.

The latest 24 hours are kept in bounded memory. Restarting the node resets
telemetry, not payout positions. The estimated rates use completed minute
buckets, accepted target difficulty minus fee work, and the full displayed
time window. A quiet or stale adapter feed, warm-up, or capacity limit is
explicitly indicated. Counts and best submitted difficulty include accepted
work on the opted-in channel even during hosted fee slices. None of these
measurements proves that GridPool has paid out a block.

Before enabling the public page, verify a real anonymous and named miner on
the deployed adapter, including slot-0 attribution on non-fee jobs and no
public alias for the anonymous miner. Check the allowed and disallowed CORS
origins from outside the LAN. Roll back by disabling the feed and restarting
the reference node; do not change payout state.
