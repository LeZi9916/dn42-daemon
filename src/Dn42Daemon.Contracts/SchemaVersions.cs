namespace Dn42Daemon.Contracts
{

    /// <summary>
    /// Defines schema version constants for persisted document formats.
    /// </summary>
    public static class SchemaVersions
    {
        /// <summary>
        /// Schema version of the project definition format.
        /// </summary>
        public const int Project = 1;

        /// <summary>
        /// Schema version of the node configuration format.
        /// </summary>
        public const int Node = 2;

        /// <summary>
        /// Schema version of the BIRD block format.
        /// </summary>
        public const int BirdBlocks = 1;

        /// <summary>
        /// Schema version of the apply manifest format.
        /// </summary>
        public const int Manifest = 1;

        /// <summary>
        /// Schema version of the state snapshot format.
        /// </summary>
        public const int State = 1;

        /// <summary>
        /// Schema version of the daemon configuration format.
        /// </summary>
        public const int DaemonConfig = 1;

        /// <summary>
        /// Schema version of the trust store document format.
        /// </summary>
        public const int TrustStore = 1;
    }
}
