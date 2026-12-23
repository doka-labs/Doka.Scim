"""Generate the compiled EF model of a consumer host and check that the host refuses an incompatible one.

Why Python: packages are consumed outside the repository's MSBuild graph; a .NET helper inside the repository would
inherit its build properties and central package versions.
"""

from dataclasses import dataclass
from pathlib import Path

from consumer_host import Consumer

INDEX_PREFIX_LENGTH = '"Doka:MySql:IndexPrefixLength"'


@dataclass(frozen=True)
class ShapeChange:
    """One replacement in a generated model file and the diagnostic that the host must then report."""

    path: Path
    original: str
    changed: str
    diagnostic: str


@dataclass(frozen=True)
class PrefixedIndex:
    """A single-column index that MariaDB and MySQL limit to a prefix, and another column of the same entity."""

    entity: str
    column: str
    prefix_length: int
    other_variable: str

    @property
    def variable(self) -> str:
        """The name of the local variable that holds the column in the generated model."""
        return self.column[0].lower() + self.column[1:]


PREFIXED_INDEXES = (
    PrefixedIndex("ScimDeliveryMessage", "OperationId", 64, "id"),
    PrefixedIndex("ScimRecoveryRecord", "Stream", 64, "id"),
    PrefixedIndex("ScimSetDelivery", "Transaction", 36, "key"),
)


def common_changes(compiled: Path) -> list[ShapeChange]:
    """Return the shape changes that apply to every engine."""
    return [
        ShapeChange(
            compiled / "ScimIndexKeyEnvelopeEntityType.cs",
            "concurrencyToken: true,",
            "concurrencyToken: false,",
            "ScimIndexKeyEnvelope.Revision",
        ),
        ShapeChange(
            compiled / "ScimDeliveryMessageEntityType.cs",
            '"CollectionKey",\n',
            '"OldCollectionField",\n',
            "ScimDeliveryMessage.CollectionKey",
        ),
        ShapeChange(
            compiled / "ScimDeviceGrantBasisEntityType.cs",
            '"CreatorDerived",\n',
            '"OldGrantBasisField",\n',
            "device grant",
        ),
        ShapeChange(
            compiled / "ScimDeviceCreatorHoldEntityType.cs",
            '"Incarnation",\n',
            '"OldCreatorField",\n',
            "device grant",
        ),
    ]


def mysql_changes(compiled: Path) -> list[ShapeChange]:
    """Return the shape changes of the columns and index prefixes that only MariaDB and MySQL have."""
    record = compiled / "ScimResourceRecordEntityType.cs"
    changes = [
        ShapeChange(record, '"IdOrderPrefix",\n', '"OldOrderPrefix",\n', "IdOrderPrefix"),
        ShapeChange(record, "inventoryDigest, idOrderPrefix", "idOrderPrefix, inventoryDigest", "IdOrderPrefix"),
        ShapeChange(record, "UNHEX(LEFT(", "HEX(LEFT(", "IdOrderPrefix"),
    ]

    changes.extend(
        ShapeChange(
            compiled / f"{index.entity}EntityType.cs",
            f"{INDEX_PREFIX_LENGTH}, new[] {{ {index.prefix_length} }}",
            f"{INDEX_PREFIX_LENGTH}, new[] {{ 1 }}",
            f"{index.entity}.{index.column}",
        )
        for index in PREFIXED_INDEXES
    )

    return changes


def index_changes(compiled: Path, engine: str) -> list[ShapeChange]:
    """Return the index changes of an engine without index prefixes.

    The generated model must hold no prefix length and, on SQL Server, no index on one of the long columns alone.
    """
    changes: list[ShapeChange] = []
    for index in PREFIXED_INDEXES:
        path = compiled / f"{index.entity}EntityType.cs"
        diagnostic = f"{index.entity}.{index.column}"
        source = path.read_text()
        single = f"new[] {{ {index.variable} }});"
        if INDEX_PREFIX_LENGTH in source or (engine == "sqlserver" and single in source):
            raise ValueError(f"{engine} compiled model included an unqualified index for {diagnostic}.")

        if engine in ("postgres", "sqlite"):
            # Change only the shape of the index in the generated metadata.
            wider = f"new[] {{ {index.variable}, {index.other_variable} }});"
            changes.append(ShapeChange(path, single, wider, diagnostic))

        if engine == "postgres" and index.column == "Transaction":
            method = '"Doka:Scim:PostgreSqlIndexMethod"'
            changes.append(ShapeChange(path, f'{method}, "hash"', f'{method}, "btree"', diagnostic))

    return changes


def shape_changes(compiled: Path, engine: str) -> list[ShapeChange]:
    """Return the changes that each make the compiled model incompatible with the SCIM store of the engine."""
    specific = mysql_changes(compiled) if engine in ("mariadb", "mysql") else index_changes(compiled, engine)

    return [*common_changes(compiled), *specific]


def check_current_shape(consumer: Consumer) -> None:
    """Change one store shape at a time in the compiled model and check that the host refuses each change."""
    changes = shape_changes(consumer.host / "Compiled", consumer.engine)
    originals = {change.path: change.path.read_text() for change in changes}
    try:
        # Exercise independent stale shapes in the package consumer's optimized EF model.
        for change in changes:
            source = originals[change.path]
            if source.count(change.original) != 1:
                raise ValueError(
                    f"Expected exactly one compiled metadata declaration for {change.original!r} in {change.path.name}."
                )

            change.path.write_text(source.replace(change.original, change.changed))
            consumer.dotnet("build", "--no-restore")
            consumer.dotnet("run", "--no-build", "--", "reject-shape", change.diagnostic)
            consumer.dotnet("run", "--no-build", "--", "reject-supplied-shape", change.diagnostic)
            change.path.write_text(source)
    finally:
        for path, source in originals.items():
            path.write_text(source)

    consumer.dotnet("build", "--no-restore")
    consumer.dotnet("run", "--no-build", "--", "verify-model")
    consumer.dotnet("run", "--no-build", "--", "verify-supplied-model")
    print(
        f"{consumer.engine} compiled EF model: {len(changes)} incompatible same-prefix shapes rejected",
        flush=True,
    )


def check_generator_level(consumer: Consumer) -> None:
    """Check that the host refuses the compiled model under another SQL Server generator level."""
    # WHY: A compiled model is bound to the SQL generator level it was built for.
    level = consumer.env["SCIM_TEST_SQL_EF_LEVEL"]
    consumer.env["SCIM_TEST_SQL_EF_LEVEL"] = "150" if level != "150" else "170"
    consumer.dotnet("run", "--no-build", "--", "reject-wrong-compiled")
    consumer.env["SCIM_TEST_SQL_EF_LEVEL"] = level
    print("SQL Server compiled model refused a different SQL generator level at the original prefix.", flush=True)


def qualify_compiled_model(consumer: Consumer) -> None:
    """Generate the compiled EF model and check that it binds and refuses an incompatible store shape.

    The host environment keeps a table prefix that does not belong to the compiled model.
    """
    consumer.ef("dbcontext", "optimize", "--no-build", "--output-dir", "Compiled", "--namespace", "Consumer.Compiled")
    consumer.dotnet("build", "--no-restore")
    consumer.dotnet("run", "--no-build", "--", "verify-model")
    if not consumer.design_only:
        consumer.dotnet("run", "--no-build", "--", "verify-compiled")

    check_current_shape(consumer)
    if consumer.engine == "sqlserver":
        check_generator_level(consumer)

    consumer.env["SCIM_TEST_PREFIX"] = "Unrelated_"
    consumer.dotnet("run", "--no-build", "--", "reject-wrong-compiled")
    print(f"{consumer.engine} compiled EF model: built, bound and incompatible prefix rejected", flush=True)
