function creditsPerPlayer(credits, playerCount) {
  return Math.floor(credits / playerCount);
}

function totalPayout(claims) {
  return claims.reduce((total, credits) => total - credits, 0);
}

module.exports = { creditsPerPlayer, totalPayout };
