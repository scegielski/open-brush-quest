// Copyright 2026 The Open Brush Authors
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Reflection;
using System.Runtime.InteropServices;
using NUnit.Framework;

namespace TiltBrush
{
    public class TestQuestSpatialAnchors
    {
        [Test]
        public void AnchorUuidUsesOpenXRByteOrderAcrossSaveAndDiscovery()
        {
            var uuid = new Guid("00112233-4455-6677-8899-aabbccddeeff");
            Span<QuestSpatialAnchors.AnchorUuid> native = stackalloc QuestSpatialAnchors.AnchorUuid[1];
            native[0] = new QuestSpatialAnchors.AnchorUuid(uuid);
            CollectionAssert.AreEqual(new byte[]
            {
                0x00, 0x11, 0x22, 0x33, 0x44, 0x55, 0x66, 0x77,
                0x88, 0x99, 0xaa, 0xbb, 0xcc, 0xdd, 0xee, 0xff
            }, MemoryMarshal.AsBytes(native).ToArray());
            Assert.That(native[0].ToGuid(), Is.EqualTo(uuid));
        }

        [TestCase("AnchorCreateInfo", 64)]
        [TestCase("AnchorCreatedEvent", 56)]
        [TestCase("ComponentStatus", 24)]
        [TestCase("ComponentStatusSetInfo", 32)]
        [TestCase("DiscoveryInfo", 32)]
        [TestCase("DiscoveryResult", 24)]
        [TestCase("DiscoveryResults", 32)]
        [TestCase("RequestCompleteEvent", 32)]
        [TestCase("SpaceLocation", 56)]
        [TestCase("SpacesSaveInfo", 32)]
        public void NativeStructSizeMatchesQuestAbi(string name, int bytes)
        {
            if (IntPtr.Size != 8)
                Assert.Ignore("The Quest build uses the 64-bit OpenXR ABI.");
            var type = typeof(QuestSpatialAnchors).GetNestedType(name, BindingFlags.NonPublic);
            Assert.That(type, Is.Not.Null);
            Assert.That(Marshal.SizeOf(type), Is.EqualTo(bytes));
        }
    }
}
