namespace API.DTOs;

/// <summary>Who is calling, as shown on the callee's incoming-call screen.</summary>
public sealed record CallPeerDto(string Id, string UserName, string? ProfilePicture);

public sealed record IncomingCallDto(Guid CallId, CallPeerDto Caller, string Kind);

/// <summary>Serialises to the browser's RTCIceServer shape: { urls, username, credential }.</summary>
public sealed record IceServerDto(string[] Urls, string? Username, string? Credential);

/// <summary>Serialises to the browser's RTCConfiguration. <c>IceTransportPolicy</c> is "all" or "relay".</summary>
public sealed record RtcConfigDto(IReadOnlyList<IceServerDto> IceServers, string IceTransportPolicy);
