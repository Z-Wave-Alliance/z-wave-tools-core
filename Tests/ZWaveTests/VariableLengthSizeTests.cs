// SPDX-License-Identifier: BSD-3-Clause
// SPDX-FileCopyrightText: Z-Wave Alliance <https://z-wavealliance.org>
using System.IO;
using System.Linq;
using NUnit.Framework;
using ZWave.Xml.Application;

namespace ZWaveTests
{
    /// <summary>
    /// A variable length parameter takes its size from another parameter. That size parameter
    /// may have more than one byte, e.g. the 16 bit 'Entry Data Length' of the Key Locker Entry
    /// Report (User Credential Command Class, version 3). Reading only its first byte turns a
    /// length of 0x0041 into 0, so the data is lost and the payload looks too long.
    /// </summary>
    [TestFixture]
    public class VariableLengthSizeTests
    {
        private const byte CommandClassId = 0x2E;
        private const byte WordLengthReport = 0x01;
        private const byte ByteLengthReport = 0x02;
        private const byte BitFieldLengthReport = 0x03;

        private const string SampleXml = @"<?xml version=""1.0"" encoding=""us-ascii""?>
<zw_classes version=""2.19.1"">
  <cmd_class key=""0x2E"" version=""1"" name=""COMMAND_CLASS_SAMPLE"" help=""Command Class Sample"">
    <cmd key=""0x01"" name=""SAMPLE_WORD_LENGTH_REPORT"" help=""Sample Word Length Report"">
      <param key=""0x00"" name=""Entry Type"" type=""BYTE"" />
      <param key=""0x01"" name=""Entry Data Length"" type=""WORD"" />
      <param key=""0x02"" name=""Entry Data"" type=""VARIANT"">
        <variant paramoffs=""1"" sizemask=""0xFF"" />
      </param>
    </cmd>
    <cmd key=""0x02"" name=""SAMPLE_BYTE_LENGTH_REPORT"" help=""Sample Byte Length Report"">
      <param key=""0x00"" name=""Data Length"" type=""BYTE"" />
      <param key=""0x01"" name=""Data"" type=""VARIANT"">
        <variant paramoffs=""0"" sizemask=""0xFF"" />
      </param>
    </cmd>
    <cmd key=""0x03"" name=""SAMPLE_BIT_FIELD_LENGTH_REPORT"" help=""Sample Bit Field Length Report"">
      <param key=""0x00"" name=""Properties1"" type=""STRUCT_BYTE"">
        <bitfield key=""0x00"" fieldname=""Size"" fieldmask=""0x07"" />
        <bitfield key=""0x01"" fieldname=""Reserved"" fieldmask=""0xF8"" shifter=""3"" />
      </param>
      <param key=""0x01"" name=""Value"" type=""VARIANT"">
        <variant paramoffs=""0"" sizemask=""0x07"" />
      </param>
    </cmd>
  </cmd_class>
</zw_classes>
";

        private string _xmlFile;
        private ZWaveDefinition _definition;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            _xmlFile = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".xml");
            File.WriteAllText(_xmlFile, SampleXml);
            _definition = ZWaveDefinition.Load(_xmlFile);
        }

        [OneTimeTearDown]
        public void OneTimeTearDown()
        {
            try
            {
                File.Delete(_xmlFile);
            }
            catch (IOException)
            {
                // A leftover temporary file must not fail the test run.
            }
        }

        private static byte[] Payload(byte command, byte[] header, int dataLength)
        {
            return new[] { CommandClassId, command }
                .Concat(header)
                .Concat(Enumerable.Range(0, dataLength).Select(x => (byte)(x + 1)))
                .ToArray();
        }

        private byte[] ParseData(byte[] payload, string paramName)
        {
            _definition.ParseApplicationObject(payload, out CommandClassValue[] values);
            Assert.IsNotNull(values);
            ParamValue data = values.Single().CommandValue.ParamValues.Single(x => x.ParamDefinition.Text == paramName);
            return data.ByteValueList.ToArray();
        }

        [TestCase(0x0000, 0)]
        [TestCase(0x0041, 65)]  // Aliro Reader Key Pair: public key only
        [TestCase(0x0112, 274)] // Aliro Reader Certificate: more than 255 bytes
        public void ParseApplicationObject_WordLength_ReadsAllDataBytes(int length, int expectedDataBytes)
        {
            byte[] payload = Payload(WordLengthReport, new byte[] { 0x02, (byte)(length >> 8), (byte)length }, expectedDataBytes);

            byte[] data = ParseData(payload, "Entry Data");

            Assert.AreEqual(expectedDataBytes, data.Length);
            CollectionAssert.AreEqual(payload.Skip(5).ToArray(), data);
            Assert.AreEqual(ZWaveDefinition.PayloadParseResultType.Success, _definition.ValidatePayloadLength(payload, 1).Type);
        }

        [Test]
        public void ParseApplicationObject_WordLengthBeyondPayload_StopsAtPayloadEnd()
        {
            byte[] payload = Payload(WordLengthReport, new byte[] { 0x02, 0xFF, 0xFF }, 4);

            byte[] data = ParseData(payload, "Entry Data");

            Assert.AreEqual(4, data.Length);
        }

        [Test]
        public void ValidatePayloadLength_WordLengthTooSmall_PayloadTooLong()
        {
            byte[] payload = Payload(WordLengthReport, new byte[] { 0x02, 0x00, 0x40 }, 65);

            Assert.AreEqual(ZWaveDefinition.PayloadParseResultType.PayloadTooLong, _definition.ValidatePayloadLength(payload, 1).Type);
        }

        [Test]
        public void ParseApplicationObject_ByteLength_ReadsAllDataBytes()
        {
            byte[] payload = Payload(ByteLengthReport, new byte[] { 0x05 }, 5);

            CollectionAssert.AreEqual(payload.Skip(3).ToArray(), ParseData(payload, "Data"));
        }

        [Test]
        public void ParseApplicationObject_BitFieldLength_UsesOnlyTheBitField()
        {
            // Size = 3 in the lower bits, the reserved bits are set and must not count.
            byte[] payload = Payload(BitFieldLengthReport, new byte[] { 0xFB }, 3);

            CollectionAssert.AreEqual(payload.Skip(3).ToArray(), ParseData(payload, "Value"));
        }
    }
}
