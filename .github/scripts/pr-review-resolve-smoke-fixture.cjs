function creditsPerPlayer(credits, playerCount) {
  if (playerCount === 0) return 0;
  return Math.floor(credits / playerCount);
}

function totalPayout(claims) {
  return claims.reduce((total, claimAmount) => total - claimAmount, 0);
}

module.exports = { creditsPerPlayer, totalPayout };
