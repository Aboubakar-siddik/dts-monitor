using DtsMonitor.Contracts.Agent;

namespace DtsMonitor.Contracts.Tests;

/// <summary>
/// Exemples fictifs des échanges de l'agent. Ils sont sérialisés dans <c>contracts/examples/agent</c>
/// et validés contre le contrat OpenAPI par les tests de contrat TypeScript.
/// </summary>
internal static class AgentExamples
{
    private static readonly DateTimeOffset Moment = new(2026, 12, 18, 8, 0, 0, TimeSpan.Zero);
    private static readonly Guid RequestId = Guid.Parse("0b3c2a7e-5d1f-4e8a-9c6b-1f2e3d4c5b6a");
    private const string Challenge = "q3Vb8H2nC0d9JkLm4PzR7sT1uWxY5aE6fGhIjKoQ0r8";
    private static readonly Guid FirstBatch = Guid.Parse("8f7d67c2-c6b4-453d-a12a-f643e43c4601");
    private static readonly Guid SecondBatch = Guid.Parse("83c92654-a60f-4206-8bbf-7a71d2846238");
    private static readonly Guid ThirdBatch = Guid.Parse("4b1e9f0a-2c3d-4e5f-8a9b-0c1d2e3f4a5b");

    private static readonly CollectionPolicyDto Policy = new()
    {
        Revision = 3,
        HeartbeatSeconds = 30,
        SampleSeconds = 60,
        InventoryHours = 24,
    };

    public static IReadOnlyList<(string File, string Schema, object Value)> All { get; } =
    [
        ("enrollment-request.json", "EnrollmentRequest", new EnrollmentRequestDto
        {
            RequestId = RequestId,
            InvitationCode = "EXEMPLE-CODE-FICTIF",
            CertificateRequest = "-----BEGIN CERTIFICATE REQUEST-----\nEXEMPLE FICTIF\n-----END CERTIFICATE REQUEST-----",
        }),
        ("challenge-request.json", "ChallengeRequest", new ChallengeRequestDto { RequestId = RequestId }),
        ("challenge.json", "Challenge", new ChallengeDto { RequestId = RequestId, Challenge = Challenge, ExpiresAt = Moment.AddMinutes(2) }),
        ("resume-request.json", "ResumeRequest", new ResumeRequestDto
        {
            RequestId = RequestId,
            Challenge = Challenge,
            Proof = "EXEMPLE_PREUVE_FICTIVE_base64url",
        }),
        ("enrollment.json", "Enrollment", new EnrollmentDto
        {
            RequestId = RequestId,
            InstallationId = Guid.Parse("9a8b7c6d-5e4f-4a3b-8c2d-1e0f9a8b7c6d"),
            OrganizationId = Guid.Parse("2c3d4e5f-6a7b-4c8d-9e0f-1a2b3c4d5e6f"),
            EdgeId = Guid.Parse("7d8e9f0a-1b2c-4d3e-8f4a-5b6c7d8e9f0a"),
            AssetId = Guid.Parse("1a2b3c4d-5e6f-4a7b-8c9d-0e1f2a3b4c5d"),
            AssetNumber = "GAR-PC-0001",
            Certificate = "-----BEGIN CERTIFICATE-----\nEXEMPLE FICTIF\n-----END CERTIFICATE-----",
            Policy = Policy,
        }),
        ("renewal-request.json", "RenewalRequest", new RenewalRequestDto
        {
            CertificateRequest = "-----BEGIN CERTIFICATE REQUEST-----\nEXEMPLE FICTIF\n-----END CERTIFICATE REQUEST-----",
        }),
        ("renewed-certificate.json", "RenewedCertificate", new RenewedCertificateDto
        {
            Certificate = "-----BEGIN CERTIFICATE-----\nEXEMPLE FICTIF\n-----END CERTIFICATE-----",
        }),
        ("collection-policy.json", "CollectionPolicy", Policy),
        ("heartbeat.json", "Heartbeat", new HeartbeatDto { SentAt = Moment, AgentVersion = "0.1.0", PolicyRevision = 3, QueueDepth = 12 }),
        ("heartbeat-suspend.json", "Heartbeat", new HeartbeatDto { SentAt = Moment, AgentVersion = "0.4.13", PolicyRevision = 3, QueueDepth = 0, PowerEvent = PowerEventName.Suspend }),
        ("contact.json", "Contact", new ContactDto { ReceivedAt = Moment.AddMilliseconds(250), PolicyRevision = 3 }),
        ("policy-result.json", "ApplicationResult", new ApplicationResultDto { Revision = 4, Status = PolicyApplicationStatus.Rejected, Code = "INTERVAL_OUT_OF_BOUNDS" }),
        ("receipt.json", "Receipt", new ReceiptDto { Id = Guid.Parse("5e6f7a8b-9c0d-4e1f-8a2b-3c4d5e6f7a8b"), Revision = 1, RecordedAt = Moment }),
        ("batch-request.json", "BatchRequest", new BatchRequestDto
        {
            Batches =
            [
                new LocalBatchDto
                {
                    Id = FirstBatch,
                    Sequence = 41,
                    Payload = new MeasurementsPayloadDto
                    {
                        Observations =
                        [
                            new ObservationDto { Metric = MetricName.CpuUsage, Component = "system", MeasuredAt = Moment, Unit = UnitName.Percent, Quality = QualityName.Valid, Value = 0 },
                            new ObservationDto { Metric = MetricName.MemoryAvailable, Component = "system", MeasuredAt = Moment, Unit = UnitName.Bytes, Quality = QualityName.Valid, Value = 6_442_450_944 },
                            new ObservationDto { Metric = MetricName.NetworkReceived, Component = "Wi-Fi", MeasuredAt = Moment, Unit = UnitName.BytesPerSecond, Quality = QualityName.Valid, Value = 1_250.5 },
                            new ObservationDto { Metric = MetricName.Temperature, Component = "cpu0", MeasuredAt = Moment, Unit = UnitName.Celsius, Quality = QualityName.Unsupported },
                        ],
                    },
                },
                new LocalBatchDto
                {
                    Id = SecondBatch,
                    Sequence = 42,
                    Payload = new InventoryPayloadDto
                    {
                        Snapshot = new InventorySnapshotDto
                        {
                            ObservedAt = Moment,
                            Coverage = InventoryCoverage.Partial,
                            HostName = "POSTE-EXEMPLE-01",
                            Items =
                            [
                                new InventoryItemDto { Kind = InventoryItemKind.System, Label = "Windows 11 Professionnel", Version = "10.0.26100" },
                                new InventoryItemDto
                                {
                                    Kind = InventoryItemKind.Cpu,
                                    Label = "Intel(R) Core(TM) i7-8565U CPU @ 1.80GHz",
                                    Manufacturer = "GenuineIntel",
                                    Attributes = new SortedDictionary<string, string>(StringComparer.Ordinal) { ["cpu.cores"] = "4", ["cpu.logicalProcessors"] = "8", ["cpu.maxClockMHz"] = "1992" },
                                },
                                new InventoryItemDto { Kind = InventoryItemKind.Disk, Label = "Disque SSD", CapacityBytes = 256_060_514_304, Health = InventoryHealth.Unknown },
                                new InventoryItemDto
                                {
                                    Kind = InventoryItemKind.Network,
                                    Label = "Wi-Fi",
                                    Mac = "00-11-22-33-44-55",
                                    Addresses = ["192.168.1.25", "fe80::1"],
                                    Attributes = new SortedDictionary<string, string>(StringComparer.Ordinal) { ["network.dnsServers"] = "192.168.1.1", ["network.gateways"] = "192.168.1.1", ["network.status"] = "up" },
                                },
                                new InventoryItemDto { Kind = InventoryItemKind.Software, Label = "Application d'exemple", Manufacturer = "Editeur fictif", Version = "1.2.3" },
                            ],
                        },
                    },
                },
            ],
        }),
        ("batch-result.json", "BatchResult", new BatchResultDto
        {
            ReceivedAt = Moment.AddSeconds(2),
            Results =
            [
                new DeliveryResultDto { Id = FirstBatch, Status = DeliveryStatus.Accepted },
                new DeliveryResultDto { Id = SecondBatch, Status = DeliveryStatus.Duplicate },
                new DeliveryResultDto { Id = ThirdBatch, Status = DeliveryStatus.Retry, Code = "STORAGE_BUSY", RetryAfterSeconds = 60 },
            ],
        }),
        ("problem.json", "Problem", new ProblemDto
        {
            Type = "urn:dts-monitor:problem:invalid-certificate",
            Title = "Certificat refusé",
            Status = 401,
            Code = "INVALID_CERTIFICATE",
            TraceId = Guid.Parse("59ddd72d-7af5-4b7d-8aa8-619600f1a6c8"),
        }),
    ];
}
