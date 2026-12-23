/* Every kind of value, from C: what a program makes and reads one part at a time. */
#include "team.h"

#include <inttypes.h>
#include <stdio.h>
#include <string.h>

static team_runtime *runtime;

static void say(const char *what, team_status status) {
    printf("%s: %d%s%s\n", what, (int)status, status == 0 ? "" : " ", status == 0 ? "" : team_error_code(runtime));
}

static void nullable(void) {
    int64_t number = 9, out = -1;
    bool there = true;
    say("half(9)", team_half(runtime, &number, &there, &out));
    printf("  %s %" PRId64 "\n", there ? "there" : "null", out);
    say("half(null)", team_half(runtime, NULL, &there, &out));
    printf("  %s %" PRId64 "\n", there ? "there" : "null", out);
    team_string text;
    say("shout(\"été 🐸\")", team_shout(runtime, "été 🐸", strlen("été 🐸"), &text));
    printf("  %s\n", text.utf8);
    team_string_free(&text);
    say("shout(null)", team_shout(runtime, NULL, 0, &text));
    printf("  %s\n", text.utf8 == NULL ? "null" : text.utf8);
    team_Spot at = { 1, 2 }, other;
    say("mirror", team_mirror(runtime, &at, &there, &other));
    printf("  %s %g %g\n", there ? "there" : "null", other.x, other.y);
    say("mirror(null)", team_mirror(runtime, NULL, &there, &other));
    printf("  %s\n", there ? "there" : "null");
    team_Medal medal = team_Medal_Bronze, next;
    say("better(Bronze)", team_better(runtime, &medal, &there, &next));
    printf("  %s %d\n", there ? "there" : "null", (int)next);
    medal = 7;
    say("better(7)", team_better(runtime, &medal, &there, &next));
    team_Tally *tally = NULL, *same = NULL;
    say("Tally_new", team_Tally_new(runtime, 5, &tally));
    say("either(null, tally)", team_either(runtime, NULL, tally, &same));
    team_Tally_add(runtime, same, 2, NULL);
    team_Tally_get_count(runtime, tally, &out);
    printf("  the same object: %" PRId64 "\n", out);
    team_Tally_release(same);
    say("either(null, null)", team_either(runtime, NULL, NULL, &same));
    printf("  %s\n", same == NULL ? "null" : "an object");
    team_Tally_release(tally);
}

static void collections(void) {
    int64_t out = 0;
    team_List_Int *numbers = NULL;
    say("List<Int>()", team_List_Int_new(runtime, &numbers));
    for (int64_t k = 1; k <= 4; k++)
        team_List_Int_add(runtime, numbers, k);
    team_List_Int_set(runtime, numbers, 0, 100);
    say("total", team_total(runtime, numbers, &out));
    printf("  %" PRId64 "\n", out);
    say("numbers[9]", team_List_Int_get(runtime, numbers, 9, &out));
    team_List_Int_release(numbers);
    say("upTo(5)", team_upTo(runtime, 5, &numbers));
    int64_t count = 0;
    team_List_Int_count(runtime, numbers, &count);
    for (int64_t k = 0; k < count; k++) {
        team_List_Int_get(runtime, numbers, k, &out);
        printf("  %" PRId64, out);
    }
    printf("\n");
    team_List_Int_release(numbers);

    team_List_String *names = NULL;
    team_List_String_new(runtime, &names);
    team_List_String_add(runtime, names, "Kim", 3);
    team_List_String_add(runtime, names, "Zoé", 4);
    team_List_Player *players = NULL;
    say("roster", team_roster(runtime, names, &players));
    team_List_Player_count(runtime, players, &count);
    for (int64_t k = 0; k < count; k++) {
        team_Player *player = NULL;
        team_string name;
        bool there;
        team_Spot at;
        team_List_String *tags = NULL;
        team_List_Player_get(runtime, players, k, &player);
        team_Player_get_name(runtime, player, &name);
        team_Player_get_points(runtime, player, &out);
        team_Player_get_at(runtime, player, &there, &at);
        team_Player_get_tags(runtime, player, &tags);
        team_string tag;
        team_List_String_get(runtime, tags, 0, &tag);
        printf("  %s %" PRId64 " %s %g %s\n", name.utf8, out, there ? "at" : "nowhere", at.y, tag.utf8);
        team_string_free(&name);
        team_string_free(&tag);
        team_List_String_release(tags);
        team_Player_release(player);
    }
    team_Map_String_Int *points = NULL;
    say("points", team_points(runtime, players, &points));
    team_Map_String_Int_count(runtime, points, &count);
    for (int64_t k = 0; k < count; k++) {
        team_string key;
        team_Map_String_Int_key_at(runtime, points, k, &key);
        team_Map_String_Int_value_at(runtime, points, k, &out);
        printf("  %s=%" PRId64, key.utf8, out);
        team_string_free(&key);
    }
    printf("\n");
    bool has = false;
    team_Map_String_Int_set(runtime, points, "Lou", 3, 5);
    team_Map_String_Int_has(runtime, points, "Lou", 3, &has);
    printf("  Lou: %d\n", (int)has);
    say("points[\"nobody\"]", team_Map_String_Int_get(runtime, points, "nobody", 6, &out));
    team_Map_String_Int_release(points);
    team_List_Player_release(players);
    team_List_String_release(names);

    team_Set_String *letters = NULL;
    say("letters(\"abca\")", team_letters(runtime, "abca", 4, &letters));
    team_Set_String_count(runtime, letters, &count);
    team_Set_String_has(runtime, letters, "b", 1, &has);
    printf("  %" PRId64 " letters, b: %d\n", count, (int)has);
    team_Set_String_release(letters);

    team_Player *made = NULL;
    team_Spot at = { 3, 4 };
    team_List_String *none = NULL;
    team_List_String_new(runtime, &none);
    say("Player(...)", team_Player_new(runtime, "Ada", 3, 12, &at, none, &made));
    say("Player without tags", team_Player_new(runtime, "Ada", 3, 12, &at, NULL, NULL));
    team_Player_release(made);
    team_List_String_release(none);
}

static void enums(void) {
    team_Move *move = NULL, *part = NULL;
    team_string text;
    say("Move.Run(3.5)", team_Move_new_Run(runtime, 3.5, &move));
    team_describe(runtime, move, &text);
    printf("  %s\n", text.utf8);
    team_string_free(&text);
    int32_t variant = -1;
    double speed = 0;
    team_Move_variant(runtime, move, &variant);
    team_Move_get_Run_value(runtime, move, &speed);
    printf("  variant %d, speed %g\n", (int)variant, speed);
    say("its text of a Pass", team_Move_get_Pass_value1(runtime, move, &text));
    team_Move_release(move);
    say("plan()", team_plan(runtime, &move));
    team_List_Move *moves = NULL;
    int64_t count = 0;
    team_Move_get_Combo_value(runtime, move, &moves);
    team_List_Move_count(runtime, moves, &count);
    for (int64_t k = 0; k < count; k++) {
        team_List_Move_get(runtime, moves, k, &part);
        team_describe(runtime, part, &text);
        printf("  %s\n", text.utf8);
        team_string_free(&text);
        team_Move_release(part);
    }
    team_List_Move_release(moves);
    team_Move_release(move);
}

int main(void) {
    if (team_runtime_create(&runtime) != TEAM_OK)
        return 1;
    nullable();
    collections();
    enums();
    team_runtime_destroy(runtime);
    return 0;
}
