/* What the generated code holds otherwise than as 16-byte values (Kinds.typed, FullWriter): the elements of a list that
 * are all Ints, all Floats, all Bools or all records of these alone, one after the other without a tag; a record or an
 * enum value by its parts, which only becomes a cell where any value can go. Included by fletllvm-full-rt.c, after the
 * module's descriptors: these functions make and read what crosses from one form to the other. */

/* The lists by the form the code names them with: 0 values of any kind, -1 the same when none is ever on a cycle, 1 Int,
 * 2 Float, 3 Bool; from 8 to 63 values of one kind that have a cell, each by its address: 8, twice the number the code
 * gives that kind (Kinds.typed) and 1 when they can be on a cycle, the whole negated for a list that never is on one; 64
 * and more: 64 more than the number of a record, whose fields then lie in a row (FletLlvmRecordDesc). */
static const FrogletListDef fletllvm_i64_list_def = { "List<Int>", FROGLET_INTEGER, sizeof(int64_t), NULL, false, false };
static const FrogletListDef fletllvm_f64_list_def = { "List<Float>", FROGLET_FLOAT, sizeof(double), NULL, false, false };
static const FrogletListDef fletllvm_bool_list_def = { "List<Bool>", FROGLET_BOOL, sizeof(bool), NULL, false, false };

#define FLETLLVM_ADDRESSES(TAG, CYCLIC) \
    { "List<Any>", FROGLET_INTEGER, sizeof(uint64_t), NULL, FROGLET_BY_ADDRESS, CYCLIC, TAG }
/* Of kind `BASE`: whose elements and itself are never on a cycle, whose elements can be, and both. */
#define FLETLLVM_KIND(BASE) \
    { FLETLLVM_ADDRESSES(((BASE) < 16 ? (BASE) : (BASE) + 16) | ((BASE) == 8 ? FROGLET_PLACE_ENUM : 0u), false), \
      FLETLLVM_ADDRESSES(((BASE) < 16 ? (BASE) : (BASE) + 16) | ((BASE) == 8 ? FROGLET_PLACE_ENUM : FROGLET_AUX_CYCLIC << 8), false), \
      FLETLLVM_ADDRESSES(((BASE) < 16 ? (BASE) : (BASE) + 16) | ((BASE) == 8 ? FROGLET_PLACE_ENUM : FROGLET_AUX_CYCLIC << 8), true) }
static const FrogletListDef fletllvm_address_lists[][3] = {
    FLETLLVM_KIND(4), FLETLLVM_KIND(5), FLETLLVM_KIND(6), FLETLLVM_KIND(7), FLETLLVM_KIND(8), FLETLLVM_KIND(9),
    FLETLLVM_KIND(10), FLETLLVM_KIND(11), FLETLLVM_KIND(12), FLETLLVM_KIND(13), FLETLLVM_KIND(14), FLETLLVM_KIND(15),
    FLETLLVM_KIND(16), FLETLLVM_KIND(17), FLETLLVM_KIND(18), FLETLLVM_KIND(19), FLETLLVM_KIND(20), FLETLLVM_KIND(21),
    FLETLLVM_KIND(22), FLETLLVM_KIND(23)
};
#undef FLETLLVM_KIND
#undef FLETLLVM_ADDRESSES

static const FrogletListDef *fletllvm_list_def(FletLlvmModule *mod, int32_t form) {
    int32_t kind = (form < 0 ? -form : form) - 16;
    if (kind >= 0 && kind < 40)
        return &fletllvm_address_lists[kind >> 1][(kind & 1) == 0 ? 0 : form < 0 ? 1 : 2];
    switch (form) {
    case -1: return &fletllvm_plain_list_def;
    case 0: return &fletllvm_any_list_def;
    case 1: return &fletllvm_i64_list_def;
    case 2: return &fletllvm_f64_list_def;
    case 3: return &fletllvm_bool_list_def;
    default: return &mod->records[form - 64].row_def;
    }
}

/* A record whose values the code holds by their parts, all numbers and Bools: how a list lays them, `words` of 8 bytes
 * for each, a part's kind and place given by fletllvm_mod_set_record_part (a record in it: its number, else -1). */
FROGLET_SMALL void fletllvm_mod_set_record_row(FletLlvmModule *mod, int32_t record, int32_t words) {
    if (mod->shared || record < 0 || record >= mod->record_count)
        return;
    FletLlvmRecordDesc *r = &mod->records[record];
    r->slots = (FrogletFieldSlot *)calloc((size_t)r->field_count + 1, sizeof *r->slots);
    r->row = r->rt_def;
    r->row.slots = r->slots;
    r->row.cell_size = (uint16_t)(sizeof(FrogletRecordHeader) + (size_t)words * 8);
    r->row_def = (FrogletListDef){ "List<record>", FROGLET_RECORD, (uint16_t)(words * 8), &r->row, false, false };
}

FROGLET_SMALL void fletllvm_mod_set_record_part(FletLlvmModule *mod, int32_t record, int32_t field, int32_t kind, int32_t word, int32_t inner) {
    if (mod->shared || record < 0 || record >= mod->record_count || mod->records[record].slots == NULL)
        return;
    FrogletFieldSlot *slot = &mod->records[record].slots[field];
    slot->offset = (uint16_t)(sizeof(FrogletRecordHeader) + (size_t)word * 8);
    slot->kind = (uint8_t)kind;
    slot->record = inner >= 0 ? &mod->records[inner].row : NULL;
}

/* A record's fields as a list lays them, at `at`, in a cell of values as the code reads it. */
static FrogletValue fletllvm_record_of_row(const FrogletRecordDef *row, const char *at, FrogletStatus *status) {
    const FletLlvmRecordDesc *desc = (const FletLlvmRecordDesc *)(const void *)((const char *)row - offsetof(FletLlvmRecordDesc, row));
    FrogletValue made = froglet_record_new(&desc->rt_def, status);
    if (froglet_failed(status))
        return froglet_null();
    FrogletRecord *cell = froglet_as_record(made);
    for (int32_t i = 0; i < desc->field_count; i++) {
        const FrogletFieldSlot *slot = &desc->slots[i];
        const char *part = at + (slot->offset - sizeof(FrogletRecordHeader));
        FrogletValue field = slot->kind == FROGLET_RECORD ? fletllvm_record_of_row(slot->record, part, status) : froglet_slot_read_at(part, slot);
        froglet_record_set_part(cell, i, field);
    }
    return made;
}

/* The other way: what the cell `value` holds in a row at `at`; false when it is not a record of that row. */
static bool fletllvm_row_of_record(const FrogletRecordDef *row, char *at, FrogletValue value) {
    const FletLlvmRecordDesc *desc = (const FletLlvmRecordDesc *)(const void *)((const char *)row - offsetof(FletLlvmRecordDesc, row));
    if (value.kind != FROGLET_RECORD || froglet_definition_of(froglet_as_record(value)) != &desc->rt_def)
        return false;
    const FrogletRecord *cell = froglet_as_record(value);
    for (int32_t i = 0; i < desc->field_count; i++) {
        const FrogletFieldSlot *slot = &desc->slots[i];
        char *part = at + (slot->offset - sizeof(FrogletRecordHeader));
        if (slot->kind == FROGLET_RECORD) {
            if (!fletllvm_row_of_record(slot->record, part, froglet_record_part(cell, i)))
                return false;
        } else {
            FrogletValue field = froglet_record_part(cell, i);
            memcpy(part, &field.payload.bits, 8);
        }
    }
    return true;
}

/* Element `index` of a list, whatever holds it, with a count of its own. */
static FrogletValue fletllvm_element(const FrogletList *list, int64_t index, FrogletStatus *status) {
    const FrogletListDef *definition = list->definition;
    if (definition->holds_references)
        return froglet_retain(froglet_list_lent(list, index));
    const char *at = (const char *)list->items + (size_t)index * definition->element_size;
    switch (definition->element_kind) {
    case FROGLET_INTEGER: return froglet_from_i64(((const int64_t *)list->items)[index]);
    case FROGLET_FLOAT: return froglet_from_f64(((const double *)list->items)[index]);
    case FROGLET_BOOL: return froglet_from_bool(((const uint8_t *)list->items)[index] != 0);
    case FROGLET_SLOT_UINT8: return froglet_from_i64(((const uint8_t *)list->items)[index]);
    case FROGLET_RECORD: return fletllvm_record_of_row(definition->record, at, status);
    default: return froglet_null();
    }
}

/* Whether elements are written one after the other, not as values. */
static inline bool fletllvm_in_row(const FrogletList *list) { return !list->definition->holds_references; }

/* Writes `value` over place `index` of a list held in a row, whose elements hold nothing to give back; FLET2005 when the
 * list does not hold values of that kind, which the code never asks for. */
static bool fletllvm_row_write(FrogletList *list, int64_t index, FrogletValue value, FrogletStatus *status) {
    const FrogletListDef *definition = list->definition;
    char *at = (char *)list->items + (size_t)index * definition->element_size;
    bool fits = true;
    switch (definition->element_kind) {
    case FROGLET_INTEGER:
        if ((fits = value.kind == FROGLET_INTEGER))
            memcpy(at, &value.payload.bits, 8);
        break;
    case FROGLET_FLOAT: {
        double real = value.kind == FROGLET_INTEGER ? (double)froglet_as_i64(value) : froglet_as_f64(value);
        if ((fits = value.kind == FROGLET_FLOAT || value.kind == FROGLET_INTEGER))
            memcpy(at, &real, 8);
        break;
    }
    case FROGLET_BOOL:
        if ((fits = value.kind == FROGLET_BOOL))
            *(uint8_t *)at = froglet_as_bool(value);
        break;
    case FROGLET_SLOT_UINT8: *(uint8_t *)at = (uint8_t)froglet_as_i64(value); break;
    case FROGLET_RECORD: fits = fletllvm_row_of_record(definition->record, at, value); break;
    default: fits = false;
    }
    if (!fits)
        froglet_fail(status, FROGLET_FIELD_CONTRACT, "Internal error: a value of another kind for a list held in a row.");
    return fits;
}

/* Room for one more element. */
void fletllvm_list_room(uint64_t list, FrogletStatus *status) {
    froglet_list_grow((FrogletList *)(uintptr_t)list, status);
}

/* The definition of the lists of the form `form`, the same all along. */
const FrogletListDef *fletllvm_list_form(FletLlvmModule *mod, int32_t form) { return fletllvm_list_def(mod, form); }

/* A new list of the form `form` whose `count` elements the code writes next. */
uint64_t fletllvm_new_list(FletLlvmModule *mod, int32_t form, int64_t count, FrogletStatus *status) {
    FrogletValue made = froglet_list_new(fletllvm_list_def(mod, form), count, status);
    if (froglet_failed(status))
        return 0;
    froglet_as_list(made)->count = count;
    return made.payload.bits;
}

/* The list at `slot`, which the runtime made of values of any kind, made again of the form `form` unless it has it. */
void fletllvm_list_as(FletLlvmModule *mod, FrogletValue *slot, int32_t form, FrogletStatus *status) {
    if (slot->kind != FROGLET_LIST)
        return;
    const FrogletListDef *definition = fletllvm_list_def(mod, form);
    FrogletList *from = froglet_as_list(*slot);
    if (from->definition == definition || (form <= 0 && from->definition->holds_references == 1) ||
            (definition->holds_references == FROGLET_BY_ADDRESS && from->definition->holds_references == FROGLET_BY_ADDRESS &&
             from->definition->element_tag == definition->element_tag))
        return;
    if (definition->holds_references && from->definition->holds_references == 1 && from->references == 1 && from->collector == 0 &&
            from->inline_capacity <= INT32_MAX / 2) {
        /* Held by nothing else, as one the runtime has just made: the addresses close up where the values are, and the block,
         * as large, has room for twice as many. */
        for (int64_t i = 0; i < from->count; i++) {
            FrogletValue element = ((const FrogletValue *)from->items)[i];
            froglet_place_write((uint64_t *)from->items + i, definition->element_tag, element);
        }
        from->capacity *= 2;
        from->inline_capacity *= 2;
        from->definition = definition;
        if (from->items != (void *)(from + 1) && from->capacity > 256 && from->capacity / 2 > from->count) {
            void *less = froglet_mem_realloc(from->items, (size_t)from->count * sizeof(uint64_t) + sizeof(uint64_t));
            if (less != NULL) {
                from->items = less;
                from->capacity = from->count + 1;
            }
        }
        slot->auxiliary = definition->cyclic ? FROGLET_AUX_CYCLIC : 0u;
        return;
    }
    FrogletValue made = froglet_list_new(definition, from->count, status);
    if (froglet_failed(status))
        return;
    FrogletList *into = froglet_as_list(made);
    into->count = from->count;
    for (int64_t i = 0; i < from->count && !froglet_failed(status); i++) {
        FrogletValue element = fletllvm_element(from, i, status);
        if (definition->holds_references) {
            froglet_list_put(into, i, element);
            continue;
        }
        if (!froglet_failed(status))
            fletllvm_row_write(into, i, element, status);
        froglet_release(&element);
    }
    froglet_move(slot, made);
}

/* What the code reads of a record or an enum value that is null: nothing, as wide as any. */
const uint64_t fletllvm_nothing[64] = { 0 };

/* A record held by its parts, its fields lent in `fields`, in a cell; null when its tag says that it is. */
void fletllvm_box_record(FletLlvmModule *mod, int32_t record, uint64_t tag, const FrogletValue *fields, int32_t count,
    FrogletValue *out, FrogletStatus *status) {
    if ((uint8_t)tag == FROGLET_NULL)
        froglet_move(out, froglet_null());
    else
        froglet_move(out, fletllvm_make_record_with_fields(&mod->records[record].rt_def, fields, count, status));
}

/* The same of an enum value, whose tag is one more than its variant, or 0 for null: the parts past that variant's own are
 * not there. */
void fletllvm_box_enum(FletLlvmModule *mod, int32_t enum_id, uint64_t tag, const FrogletValue *parts, int32_t width,
    FrogletValue *out, FrogletStatus *status) {
    (void)width;
    if (tag == 0) {
        froglet_move(out, froglet_null());
        return;
    }
    int32_t variant = (int32_t)tag - 1;
    FletLlvmEnumDesc *e = &mod->enums[enum_id];
    int32_t count = e->arities != NULL ? e->arities[variant] : 0;
    if (count == 0) {
        /* A variant that holds nothing has one value, which is never freed (fletllvm_mod_types). */
        FrogletValue value = froglet_null();
        value.payload.reference = &mod->enum_cells[e->first_cell + variant];
        value.kind = FROGLET_ENUM;
        value.variant = (uint16_t)variant;
        froglet_assign(out, value);
        return;
    }
    fletllvm_make_enum(mod, enum_id, variant, parts, count, out, status);
}

/* How many parts a variant holds. */
FROGLET_SMALL void fletllvm_mod_set_enum_arity(FletLlvmModule *mod, int32_t enum_id, int32_t variant, int32_t arity) {
    if (mod->shared || enum_id < 0 || enum_id >= mod->enum_count)
        return;
    FletLlvmEnumDesc *e = &mod->enums[enum_id];
    if (variant < 0 || variant >= e->variant_count)
        return;
    /* Initialize the shared descriptor before publishing it to workers.
     * Libraries can have no placement table to supply this count later. */
    e->variant_defs[variant].field_count = arity;
    if (e->arities == NULL)
        e->arities = (int32_t *)calloc((size_t)e->variant_count + 1, sizeof *e->arities);
    if (e->arities != NULL)
        e->arities[variant] = arity;
}

/* The parts of an enum value in a cell, lent in `out`, null past those its variant has. */
void fletllvm_open_enum(uint64_t cell, uint64_t tag, FrogletValue *out, int32_t width) {
    const FrogletRecord *record = (const FrogletRecord *)(uintptr_t)cell;
    int32_t count = (uint8_t)tag == FROGLET_NULL ? 0 : froglet_field_count_of(record);
    for (int32_t i = 0; i < width; i++)
        out[i] = i < count ? froglet_record_part(record, i) : froglet_null();
}

FROGLET_SMALL void fletllvm_fail_part(FrogletStatus *status, int32_t kind) {
    froglet_fail(status, "FLET2005", kind == FROGLET_RECORD ? "Expected record value." : "Expected enum value.");
}
