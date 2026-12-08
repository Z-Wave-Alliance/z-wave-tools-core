// SPDX-License-Identifier: BSD-3-Clause
// SPDX-FileCopyrightText: Z-Wave Alliance <https://z-wavealliance.org>
using NUnit.Framework;
using ZWave.BasicApplication.Operations;
using ZWave.Enums;

namespace BasicApplicationTests.Operations
{
    /// <summary>
    /// How the operation that sets the requested keys of an End Device Serial API judges the response of the chip. The payloads
    /// are given from the sub command on: Sub command | length | return value.
    /// </summary>
    [TestFixture]
    public class SetSecurityInclusionRequestedKeysOperationTests
    {
        private class Operation : SetSecurityInclusionRequestedKeysOperation
        {
            public Operation()
                : base(new[] { SecuritySchemes.S2_AUTHENTICATED })
            {
            }

            public bool IsSuccess(params byte[] payload)
            {
                return IsSuccessResponse(payload);
            }
        }

        [Test]
        public void IsSuccessResponse_ReturnValueAboveZero_IsSuccess()
        {
            Assert.IsTrue(new Operation().IsSuccess(0x05, 0x01, 0x01));
        }

        [Test]
        public void IsSuccessResponse_ReturnValueZero_IsNoSuccess()
        {
            Assert.IsFalse(new Operation().IsSuccess(0x05, 0x01, 0x00));
        }

        [Test]
        public void IsSuccessResponse_UnknownSubCommand_IsNoSuccess()
        {
            Assert.IsFalse(new Operation().IsSuccess(0xFF, 0x01, 0x05));
        }

        [Test]
        public void IsSuccessResponse_NoReturnValue_IsNoSuccess()
        {
            Assert.IsFalse(new Operation().IsSuccess(0x05, 0x00));
        }
    }
}
