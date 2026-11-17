using EmulatorComparison.Tests.Constants;

namespace EmulatorComparison.Tests.Infrastructure;

[CollectionDefinition(EmulatorConstants.CollectionName)]
public sealed class EmulatorCollection : ICollectionFixture<EmulatorFixture>;
