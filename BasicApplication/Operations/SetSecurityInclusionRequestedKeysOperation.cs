// SPDX-License-Identifier: BSD-3-Clause
// SPDX-FileCopyrightText: Silicon Laboratories Inc. <https://www.silabs.com>
// SPDX-FileCopyrightText: Z-Wave Alliance <https://z-wavealliance.org>
using ZWave.BasicApplication.Enums;
using ZWave.BasicApplication.Security;
using ZWave.Enums;

namespace ZWave.BasicApplication.Operations
{
    /// <summary>
    /// HOST->ZW: REQ | 0x9C | 5 | securityKeys_bitmaskLen(1) | securityKeys_bitmask
    /// ZW->HOST: RES | 0x9C | 5 | retValLen(1) | retVal
    /// </summary>
    public class SetSecurityInclusionRequestedKeysOperation : ControlApiOperation
    {
        private const byte SUB_COMMAND = 0x05;

        private SecuritySchemes[] SecuritySchemes { get; set; }
        public SetSecurityInclusionRequestedKeysOperation(SecuritySchemes[] securitySchemes)
            : base(CommandTypes.CmdZWaveSecuritySetup, false)
        {
            SecuritySchemes = securitySchemes;
        }

        protected override byte[] CreateInputParameters()
        {
            byte mask = (byte)SecurityManagerInfo.ConvertToNetworkKeyMask(SecuritySchemes);
            return new byte[] { SUB_COMMAND, 0x01, mask };
        }

        /// <summary>
        /// Whether the response echoes the sub command and its return value is above zero. A chip that does not know the sub
        /// command answers with 0xFF in its place.
        /// </summary>
        protected override bool IsSuccessResponse(byte[] payload)
        {
            return payload != null && payload.Length > 2 && payload[0] == SUB_COMMAND && payload[2] > 0;
        }
    }
}
