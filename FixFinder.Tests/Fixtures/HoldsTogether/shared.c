/* A function called in a test can change what the file shares, so what a line gave it before the test says nothing after it. */
static int left = 0;

static int take(int many) {
    left = left - many;
    return left;
}

int drain(int many) {
    left = 1;
    if (take(many) > 5) return 0;
    if (left != 1) return 1;
    return 2;
}

int waits(int many) {
    left = 1;
    while (take(many) > 0) {
        if (left != 1) return 1;
    }
    return left;
}

int own(int many) {
    int mine = 1;
    if (take(many) > 5) return 0;
    if (mine != 1) return 1; // fails: never-true
    return 2;
}
