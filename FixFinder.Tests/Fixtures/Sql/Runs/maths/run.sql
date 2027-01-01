SELECT sqrt(16), pow(2, 10), power(9, 0.5), mod(7, 3), exp(0), log10(1000), log2(8), log(100), log(2, 8), ln(1);
SELECT ceil(1.2), ceiling(-1.2), floor(1.8), trunc(-1.8), ceil(7), typeof(ceil(7)), typeof(ceil(7.0));
SELECT round(pi(), 4), round(degrees(pi()), 4), round(radians(180), 4), round(sin(pi() / 2), 4), round(atan2(1, 1), 4);
SELECT sqrt(-1) IS NULL, ln(0) IS NULL, sqrt('four') IS NULL, sqrt(NULL) IS NULL, sqrt('4'), pow(2, NULL) IS NULL;
CREATE TABLE sides (a REAL, b REAL, c REAL AS (sqrt(a * a + b * b)) STORED);
INSERT INTO sides (a, b) VALUES (3, 4), (5, 12);
SELECT c FROM sides WHERE sqrt(c * c) = c ORDER BY c;
