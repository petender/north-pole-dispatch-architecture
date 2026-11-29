using Azure.AI.Projects.Agents;

namespace SantaWorkshop;

// Learners implement one factory at a time. Null means the lesson is not implemented.
public static class AgentLessons
{
    public static DeclarativeAgentDefinition? Mailroom(string model) => null;
    public static DeclarativeAgentDefinition? Warehouse(string model) => null;
    public static DeclarativeAgentDefinition? Wrapping(string model) => null;
    public static DeclarativeAgentDefinition? Sleigh(string model) => null;
    public static DeclarativeAgentDefinition? Delivery(string model) => null;

    public static DeclarativeAgentDefinition? Get(Elf elf, string model) => elf switch
    {
        Elf.Mailroom => Mailroom(model),
        Elf.Warehouse => Warehouse(model),
        Elf.Wrapping => Wrapping(model),
        Elf.Sleigh => Sleigh(model),
        Elf.Delivery => Delivery(model),
        _ => throw new ArgumentOutOfRangeException(nameof(elf))
    };
}
