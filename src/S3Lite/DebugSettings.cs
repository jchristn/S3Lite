namespace S3Lite
{
    using System;

    /// <summary>
    /// Debug settings.
    /// </summary>
    public class DebugSettings
    {
        #region Public-Members

        /// <summary>
        /// Enable or disable signature generation debugging.  When true, each SigV4 computation is written to
        /// <see cref="S3Client.Logger"/>.  Default is false.
        /// </summary>
        public bool Signatures { get; set; } = false;

        #endregion

        #region Private-Members

        #endregion

        #region Constructors-and-Factories

        /// <summary>
        /// Instantiate.
        /// </summary>
        public DebugSettings()
        {

        }

        #endregion

        #region Public-Methods

        #endregion

        #region Private-Methods

        #endregion
    }
}