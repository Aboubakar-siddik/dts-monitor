namespace PcSentinel.Agent.Domain.Inventory;

/// <summary>Catégories d'éléments d'inventaire.</summary>
public enum InventoryItemKind
{
    /// <summary>Système d'exploitation ou poste.</summary>
    System,

    /// <summary>Processeur.</summary>
    Cpu,

    /// <summary>Barrette de mémoire.</summary>
    Memory,

    /// <summary>Carte mère ou micrologiciel (BIOS/UEFI).</summary>
    Board,

    /// <summary>Carte graphique.</summary>
    Gpu,

    /// <summary>Disque physique.</summary>
    Disk,

    /// <summary>Volume logique.</summary>
    Volume,

    /// <summary>Interface réseau.</summary>
    Network,

    /// <summary>Logiciel installé.</summary>
    Software,
}

/// <summary>État de santé déclaré par le système pour un élément.</summary>
public enum InventoryHealth
{
    /// <summary>Normal.</summary>
    Normal,

    /// <summary>Dégradé.</summary>
    Degraded,

    /// <summary>Critique.</summary>
    Critical,

    /// <summary>Inconnu.</summary>
    Unknown,
}

/// <summary>Couverture d'un relevé d'inventaire.</summary>
public enum InventoryCoverage
{
    /// <summary>Au moins une section n'a pas pu être lue entièrement.</summary>
    Partial,

    /// <summary>Toutes les sections prévues ont été lues.</summary>
    Complete,
}
